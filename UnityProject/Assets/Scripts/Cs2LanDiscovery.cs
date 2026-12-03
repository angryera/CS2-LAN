using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

/// <summary>An immutable advertisement received from a LAN host.</summary>
public sealed class Cs2LanServer
{
    public string Id { get; private set; }
    public string Name { get; private set; }
    public string Address { get; private set; }
    public int Port { get; private set; }
    public string Map { get; private set; }
    public int Players { get; private set; }
    public int MaxPlayers { get; private set; }
    public bool FriendlyFire { get; private set; }
    public bool IsCompatible { get; private set; }
    public bool IsFull => Players >= MaxPlayers;
    public int PingMilliseconds { get; private set; }
    public DateTime LastSeen { get; private set; }

    internal Cs2LanServer(string id, string name, string address, int port,
        string map, int players, int maxPlayers, bool friendlyFire,
        bool compatible, int pingMilliseconds)
    {
        Id = id;
        Name = name;
        Address = address;
        Port = port;
        Map = map;
        Players = players;
        MaxPlayers = maxPlayers;
        FriendlyFire = friendlyFire;
        IsCompatible = compatible;
        PingMilliseconds = pingMilliseconds;
        LastSeen = DateTime.UtcNow;
    }
}

/// <summary>
/// Persistent LAN browser. Socket work never calls Unity; snapshots and events
/// are delivered on the main thread. Gameplay continues to use TCP 27015.
/// </summary>
[DisallowMultipleComponent]
public sealed class Cs2LanDiscovery : MonoBehaviour
{
    public const int DiscoveryPort = 27016;
    public static Cs2LanDiscovery Instance { get; private set; }
    public IReadOnlyList<Cs2LanServer> Servers { get; private set; } =
        Array.AsReadOnly(new Cs2LanServer[0]);
    public string Status { get; private set; } = "LAN browser is stopped.";
    public string AdvertisingError { get; private set; } = string.Empty;
    public event Action ServersChanged;

    private Cs2LanDiscoveryBackend backend;

    public static Cs2LanDiscovery EnsureInstance()
    {
        if (Instance != null) return Instance;
        return new GameObject("CS2 LAN Discovery").AddComponent<Cs2LanDiscovery>();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        if (Instance != null) Instance.DisposeBackend();
        Instance = null;
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    public void StartBrowsing()
    {
        EnsureBackend().StartBrowsing();
        Update();
    }

    /// <summary>Clears old results and starts a new query generation.</summary>
    public void Refresh()
    {
        EnsureBackend().Refresh();
        Update();
    }

    public void StopBrowsing()
    {
        if (backend == null) return;
        backend.StopBrowsing();
        Update();
    }

    public void Advertise(string serverName, string map, int port, int players,
        int maxPlayers, bool friendlyFire)
    {
        EnsureBackend().Advertise(serverName, map, port, players, maxPlayers, friendlyFire);
        Update();
    }

    public void StopAdvertising()
    {
        if (backend == null) return;
        backend.StopAdvertising();
        Update();
    }

    private Cs2LanDiscoveryBackend EnsureBackend()
    {
        if (backend == null)
            backend = new Cs2LanDiscoveryBackend(DiscoveryPort, Cs2LanSession.ProtocolVersion);
        return backend;
    }

    private void Update()
    {
        if (backend == null || !backend.TryRead(out var servers, out var status)) return;
        Servers = servers;
        Status = status;
        AdvertisingError = backend.AdvertisingError;
        ServersChanged?.Invoke();
    }

    private void OnDisable() { DisposeBackend(); }
    private void OnApplicationQuit() { DisposeBackend(); }

    private void OnDestroy()
    {
        DisposeBackend();
        if (Instance == this) Instance = null;
    }

    private void DisposeBackend()
    {
        if (backend != null) backend.Dispose();
        backend = null;
        Servers = Array.AsReadOnly(new Cs2LanServer[0]);
        Status = "LAN browser is stopped.";
        AdvertisingError = string.Empty;
    }
}

/// <summary>
/// Plain .NET socket backend, also exercised by the editor loopback check.
/// Each run owns its sockets and snapshot mailbox; cancelled runs cannot publish
/// into a replacement browser. Public methods are called on the owning thread.
/// </summary>
internal sealed class Cs2LanDiscoveryBackend : IDisposable
{
    internal const int MaxPacketBytes = 256;
    private const uint Magic = 0x44325343; // CS2D, little endian.
    private const byte WireVersion = 1;
    private const byte QueryPacket = 1;
    private const byte ReplyPacket = 2;
    private const int MaxServers = 64;
    private const int MaxAddressesPerServer = 8;
    private const int MaxNameBytes = Cs2LanHostOptions.MaximumServerNameBytes;
    private const int MaxMapBytes = 32;
    private const int MaxPacketsPerTick = 32;
    private const int MaxRepliesPerSecond = 64;
    private const int QueryIntervalMs = 2000;
    private const int AddressFreshnessMs = QueryIntervalMs * 2 + 500;
    private const int ReplyWindowMs = 5000;
    private const int ServerLifetimeMs = 8000;
    private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);
    private static readonly IReadOnlyList<Cs2LanServer> Empty = Array.AsReadOnly(new Cs2LanServer[0]);

    private sealed class Advertisement
    {
        public string Name, Map;
        public int Port, Players, MaxPlayers;
        public bool FriendlyFire;
    }

    private sealed class Run
    {
        public readonly object Gate = new object();
        public volatile bool Cancelled;
        public volatile bool Completed;
        public Socket Socket;
        public Advertisement Advertisement;
        public IReadOnlyList<Cs2LanServer> Snapshot;
        public string Status;
        public bool Changed;

        public bool Adopt(Socket socket)
        {
            lock (Gate)
            {
                if (Cancelled) { socket.Close(); return false; }
                Socket = socket;
                return true;
            }
        }

        public void Cancel()
        {
            lock (Gate)
            {
                Cancelled = true;
                if (Socket != null) Socket.Close();
                Socket = null;
            }
        }

        public void Publish(IReadOnlyList<Cs2LanServer> snapshot, string status)
        {
            lock (Gate)
            {
                if (Cancelled) return;
                Snapshot = snapshot;
                Status = status;
                Changed = true;
            }
        }

        public bool Take(out IReadOnlyList<Cs2LanServer> snapshot, out string status)
        {
            lock (Gate)
            {
                snapshot = Snapshot;
                status = Status;
                if (!Changed || Cancelled) return false;
                Changed = false;
                return true;
            }
        }
    }

    private sealed class SeenServer
    {
        public Cs2LanServer Server;
        public readonly Dictionary<string, SeenAddress> Addresses =
            new Dictionary<string, SeenAddress>(StringComparer.Ordinal);
    }

    private sealed class SeenAddress
    {
        public Cs2LanServer Server;
        public long SeenAt;
        public long QuerySentAt;
        public Guid Query;
    }

    private readonly int discoveryPort;
    private readonly int protocolVersion;
    private readonly bool loopbackOnly;
    private readonly Guid instanceId = Guid.NewGuid();
    private Run browser;
    private Run host;
    private IReadOnlyList<Cs2LanServer> servers = Empty;
    private string browserStatus = "LAN browser is stopped.";
    private string hostError;
    private bool changed;
    private bool disposed;
    public string AdvertisingError => hostError ?? string.Empty;

    // Tests use a reserved ephemeral port and loopback, leaving live LAN hosts alone.
    public Cs2LanDiscoveryBackend(int discoveryPort, int protocolVersion, bool loopbackOnly = false)
    {
        if (discoveryPort < 1 || discoveryPort > 65535) throw new ArgumentOutOfRangeException(nameof(discoveryPort));
        this.discoveryPort = discoveryPort;
        this.protocolVersion = protocolVersion;
        this.loopbackOnly = loopbackOnly;
    }

    public void StartBrowsing()
    {
        if (disposed || browser != null && !browser.Completed) return;
        StopBrowsing();
        browser = new Run();
        browserStatus = "Searching your LAN...";
        changed = true;
        Run run = browser;
        StartThread(run, () => BrowseLoop(run), "CS2 LAN discovery browser");
    }

    public void Refresh()
    {
        StopBrowsing();
        StartBrowsing();
    }

    public void StopBrowsing()
    {
        if (browser != null) browser.Cancel();
        browser = null;
        servers = Empty;
        browserStatus = "LAN browser is stopped.";
        changed = true;
    }

    public void Advertise(string name, string map, int port, int players, int maxPlayers, bool friendlyFire)
    {
        if (disposed) return;
        if (!ValidName(name) || !ValidMap(map) || port < 1 || port > 65535 ||
            maxPlayers < 2 || maxPlayers > 10 || players < 1 || players > maxPlayers)
        {
            StopAdvertising();
            hostError = "LAN advertisement unavailable: invalid server settings.";
            changed = true;
            return;
        }
        var advertisement = new Advertisement
        {
            Name = name.Trim(), Map = map, Port = port, Players = players,
            MaxPlayers = maxPlayers, FriendlyFire = friendlyFire
        };
        if (host != null && !host.Completed)
        {
            lock (host.Gate) host.Advertisement = advertisement;
            return;
        }
        StopAdvertising();
        host = new Run { Advertisement = advertisement };
        Run run = host;
        StartThread(run, () => HostLoop(run), "CS2 LAN discovery host");
    }

    public void StopAdvertising()
    {
        if (host != null) host.Cancel();
        host = null;
        hostError = null;
        changed = true;
    }

    public bool TryRead(out IReadOnlyList<Cs2LanServer> result, out string status)
    {
        if (browser != null && browser.Take(out var snapshot, out var nextStatus))
        {
            servers = snapshot ?? Empty;
            browserStatus = nextStatus;
            changed = true;
        }
        if (host != null && host.Take(out _, out var error))
        {
            hostError = error;
            changed = true;
        }
        result = servers;
        status = string.IsNullOrEmpty(hostError) ? browserStatus : browserStatus + " " + hostError;
        bool resultChanged = changed;
        changed = false;
        return resultChanged;
    }

    public void Dispose()
    {
        disposed = true;
        StopBrowsing();
        StopAdvertising();
    }

    private static void StartThread(Run run, ThreadStart action, string name)
    {
        try { new Thread(action) { IsBackground = true, Name = name }.Start(); }
        catch (Exception error)
        {
            run.Publish(Empty, "LAN discovery could not start: " + ErrorText(error));
            run.Completed = true;
        }
    }

    private void HostLoop(Run run)
    {
        Socket socket = null;
        try
        {
            socket = CreateSocket();
            if (!run.Adopt(socket)) return;
            socket.ExclusiveAddressUse = true;
            socket.Bind(new IPEndPoint(loopbackOnly ? IPAddress.Loopback : IPAddress.Any, discoveryPort));
            run.Publish(null, string.Empty);
            byte[] buffer = new byte[MaxPacketBytes + 1];
            long replyWindow = Now();
            int replies = 0;
            while (!run.Cancelled)
            {
                long now = Now();
                if (now - replyWindow >= 1000) { replyWindow = now; replies = 0; }
                for (int i = 0; i < MaxPacketsPerTick && !run.Cancelled && socket.Poll(0, SelectMode.SelectRead); i++)
                {
                    if (!Receive(socket, buffer, out int length, out var sender)) continue;
                    if (replies >= MaxRepliesPerSecond || !TryReadQuery(buffer, length, out var nonce, out long timestamp)) continue;
                    Advertisement current;
                    lock (run.Gate) current = run.Advertisement;
                    if (run.Cancelled) break;
                    byte[] reply = BuildReply(nonce, timestamp, current);
                    if (TrySend(socket, reply, sender)) replies++;
                }
                Thread.Sleep(25);
            }
        }
        catch (Exception error)
        {
            if (!run.Cancelled)
                run.Publish(null, "LAN advertisement unavailable on UDP " + discoveryPort + ": " + ErrorText(error));
        }
        finally
        {
            if (socket != null) socket.Close();
            run.Completed = true;
        }
    }

    private void BrowseLoop(Run run)
    {
        Socket socket = null;
        try
        {
            socket = CreateSocket();
            if (!run.Adopt(socket)) return;
            socket.EnableBroadcast = true;
            socket.Bind(new IPEndPoint(IPAddress.Any, 0));
            var targets = BroadcastTargets();
            var queries = new Dictionary<Guid, long>();
            var known = new Dictionary<string, SeenServer>(StringComparer.Ordinal);
            byte[] buffer = new byte[MaxPacketBytes + 1];
            long nextQuery = 0;
            while (!run.Cancelled)
            {
                long now = Now();
                bool dirty = false;
                if (now >= nextQuery)
                {
                    RemoveOldQueries(queries, now);
                    Guid nonce = Guid.NewGuid();
                    queries[nonce] = now;
                    byte[] query = BuildQuery(nonce, now);
                    int sent = 0;
                    foreach (var target in targets)
                    {
                        if (run.Cancelled) break;
                        if (TrySend(socket, query, new IPEndPoint(target, discoveryPort))) sent++;
                    }
                    if (sent == 0 && !run.Cancelled)
                        throw new IOException("Could not send LAN queries. Check your network adapter and firewall.");
                    nextQuery = now + QueryIntervalMs;
                    dirty = true;
                }
                for (int i = 0; i < MaxPacketsPerTick && !run.Cancelled && socket.Poll(0, SelectMode.SelectRead); i++)
                {
                    if (!Receive(socket, buffer, out int length, out var sender) || sender.Port != discoveryPort) continue;
                    if (!TryReadReply(buffer, length, sender.Address, queries, now, out var server, out var queryId)) continue;
                    string key = server.Id + ":" + server.Port;
                    if (!known.TryGetValue(key, out var knownServer))
                    {
                        if (known.Count >= MaxServers) continue;
                        knownServer = new SeenServer();
                        known.Add(key, knownServer);
                    }
                    long querySentAt = queries[queryId];
                    if (knownServer.Addresses.TryGetValue(server.Address, out var prior))
                    {
                        if (prior.Query == queryId || prior.QuerySentAt > querySentAt) continue;
                    }
                    else if (knownServer.Addresses.Count >= MaxAddressesPerServer)
                    {
                        // Even a machine with many NICs must be able to prefer
                        // a late loopback reply without growing the path cache.
                        string replace = null;
                        int worstPreference = AddressPreference(server.Address);
                        foreach (var address in knownServer.Addresses)
                        {
                            int preference = AddressPreference(address.Key);
                            if (preference <= worstPreference) continue;
                            replace = address.Key;
                            worstPreference = preference;
                        }
                        if (replace == null) continue;
                        knownServer.Addresses.Remove(replace);
                    }
                    knownServer.Addresses[server.Address] = new SeenAddress
                    {
                        Server = server, SeenAt = now, Query = queryId, QuerySentAt = querySentAt
                    };
                }
                var expired = new List<string>();
                foreach (var pair in known)
                {
                    SeenServer knownServer = pair.Value;
                    var expiredAddresses = new List<string>();
                    foreach (var address in knownServer.Addresses)
                        if (now - address.Value.SeenAt > ServerLifetimeMs) expiredAddresses.Add(address.Key);
                    foreach (string address in expiredAddresses) knownServer.Addresses.Remove(address);
                    Cs2LanServer previous = knownServer.Server;
                    knownServer.Server = SelectAddress(knownServer, now);
                    if (knownServer.Server == null) expired.Add(pair.Key);
                    if (!ReferenceEquals(previous, knownServer.Server)) dirty = true;
                }
                foreach (string key in expired) { known.Remove(key); dirty = true; }
                if (dirty)
                {
                    var snapshot = new List<Cs2LanServer>(known.Count);
                    foreach (var value in known.Values) snapshot.Add(value.Server);
                    snapshot.Sort((a, b) =>
                    {
                        int order = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                        if (order == 0) order = string.Compare(a.Address, b.Address, StringComparison.Ordinal);
                        return order == 0 ? a.Port.CompareTo(b.Port) : order;
                    });
                    run.Publish(snapshot.AsReadOnly(), snapshot.Count == 0
                        ? "No LAN servers found. Hosts must be on the same network."
                        : snapshot.Count + (snapshot.Count == 1 ? " LAN server found." : " LAN servers found."));
                }
                Thread.Sleep(25);
            }
        }
        catch (Exception error)
        {
            if (!run.Cancelled)
                run.Publish(Empty, "LAN discovery unavailable: " + ErrorText(error));
        }
        finally
        {
            if (socket != null) socket.Close();
            run.Completed = true;
        }
    }

    private static Cs2LanServer SelectAddress(SeenServer known, long now)
    {
        SeenAddress current = null;
        if (known.Server != null) known.Addresses.TryGetValue(known.Server.Address, out current);
        SeenAddress selected = current != null && now - current.SeenAt <= AddressFreshnessMs ? current : null;
        foreach (SeenAddress candidate in known.Addresses.Values)
        {
            if (now - candidate.SeenAt > AddressFreshnessMs) continue;
            // A loopback reply proves the host is local. Otherwise retain a
            // responding address so NIC reply order never changes the endpoint.
            if (selected == null || AddressPreference(candidate.Server.Address) < AddressPreference(selected.Server.Address))
                selected = candidate;
        }
        if (selected != null) return selected.Server;
        // A brief missed query keeps the existing row until the normal TTL.
        if (current != null) return current.Server;
        foreach (SeenAddress candidate in known.Addresses.Values)
            if (selected == null || candidate.SeenAt > selected.SeenAt) selected = candidate;
        return selected != null ? selected.Server : null;
    }

    private static int AddressPreference(string address)
    {
        if (address == "127.0.0.1") return 0;
        return IPAddress.IsLoopback(IPAddress.Parse(address)) ? 1 : 2;
    }

    private static Socket CreateSocket()
    {
        return new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp)
        {
            Blocking = false,
            ReceiveBufferSize = 16384,
            SendBufferSize = 8192
        };
    }

    private static bool Receive(Socket socket, byte[] buffer, out int length, out IPEndPoint sender)
    {
        length = 0;
        sender = null;
        EndPoint source = new IPEndPoint(IPAddress.Any, 0);
        try { length = socket.ReceiveFrom(buffer, 0, buffer.Length, SocketFlags.None, ref source); }
        catch (SocketException error)
        {
            if (error.SocketErrorCode == SocketError.WouldBlock || error.SocketErrorCode == SocketError.MessageSize ||
                error.SocketErrorCode == SocketError.ConnectionReset) return false;
            throw;
        }
        sender = source as IPEndPoint;
        return length >= 30 && length <= MaxPacketBytes && sender != null &&
            sender.Port != 0 && IsUnicast(sender.Address);
    }

    private static bool TrySend(Socket socket, byte[] packet, IPEndPoint endpoint)
    {
        try { return socket.SendTo(packet, endpoint) == packet.Length; }
        catch (SocketException) { return false; }
        catch (ObjectDisposedException) { return false; }
    }

    private List<IPAddress> BroadcastTargets()
    {
        var targets = new List<IPAddress> { IPAddress.Loopback };
        if (loopbackOnly) return targets;
        targets.Add(IPAddress.Broadcast);
        try
        {
            foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != OperationalStatus.Up ||
                    adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                    adapter.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                foreach (var unicast in adapter.GetIPProperties().UnicastAddresses)
                {
                    if (targets.Count >= 32) return targets;
                    if (unicast.Address.AddressFamily != AddressFamily.InterNetwork || unicast.IPv4Mask == null) continue;
                    byte[] address = unicast.Address.GetAddressBytes();
                    byte[] mask = unicast.IPv4Mask.GetAddressBytes();
                    if (mask.Length != 4 || (mask[0] | mask[1] | mask[2] | mask[3]) == 0 ||
                        (mask[0] & mask[1] & mask[2] & mask[3]) == 255) continue;
                    for (int i = 0; i < 4; i++) address[i] = (byte)(address[i] | ~mask[i]);
                    var target = new IPAddress(address);
                    if (!targets.Contains(target)) targets.Add(target);
                }
            }
        }
        catch (NetworkInformationException) { }
        catch (SocketException) { }
        return targets;
    }

    private byte[] BuildReply(Guid nonce, long timestamp, Advertisement advertisement)
    {
        using (var stream = new MemoryStream())
        using (var writer = new BinaryWriter(stream, StrictUtf8))
        {
            WriteHeader(writer, ReplyPacket, nonce, timestamp);
            writer.Write(instanceId.ToByteArray());
            writer.Write((ushort)protocolVersion);
            writer.Write((ushort)advertisement.Port);
            writer.Write((byte)advertisement.Players);
            writer.Write((byte)advertisement.MaxPlayers);
            writer.Write((byte)(advertisement.FriendlyFire ? 1 : 0));
            WriteText(writer, advertisement.Name);
            WriteText(writer, advertisement.Map);
            return stream.ToArray();
        }
    }

    private static byte[] BuildQuery(Guid nonce, long timestamp)
    {
        using (var stream = new MemoryStream())
        using (var writer = new BinaryWriter(stream, StrictUtf8))
        {
            WriteHeader(writer, QueryPacket, nonce, timestamp);
            return stream.ToArray();
        }
    }

    private static void WriteHeader(BinaryWriter writer, byte type, Guid nonce, long timestamp)
    {
        writer.Write(Magic);
        writer.Write(WireVersion);
        writer.Write(type);
        writer.Write(nonce.ToByteArray());
        writer.Write(timestamp);
    }

    private static bool ReadHeader(BinaryReader reader, byte type, out Guid nonce, out long timestamp)
    {
        nonce = Guid.Empty;
        timestamp = 0;
        if (reader.ReadUInt32() != Magic || reader.ReadByte() != WireVersion || reader.ReadByte() != type) return false;
        nonce = new Guid(reader.ReadBytes(16));
        timestamp = reader.ReadInt64();
        return nonce != Guid.Empty;
    }

    private static bool TryReadQuery(byte[] packet, int length, out Guid nonce, out long timestamp)
    {
        nonce = Guid.Empty;
        timestamp = 0;
        if (length != 30) return false;
        using (var reader = new BinaryReader(new MemoryStream(packet, 0, length, false), StrictUtf8))
            return ReadHeader(reader, QueryPacket, out nonce, out timestamp);
    }

    private bool TryReadReply(byte[] packet, int length, IPAddress sender,
        Dictionary<Guid, long> queries, long now, out Cs2LanServer server, out Guid nonce)
    {
        server = null;
        nonce = Guid.Empty;
        if (length < 57 || length > MaxPacketBytes) return false;
        try
        {
            using (var stream = new MemoryStream(packet, 0, length, false))
            using (var reader = new BinaryReader(stream, StrictUtf8))
            {
                if (!ReadHeader(reader, ReplyPacket, out nonce, out long echoedTimestamp) ||
                    !queries.TryGetValue(nonce, out long sentAt) || sentAt != echoedTimestamp ||
                    now < sentAt || now - sentAt > ReplyWindowMs) return false;
                Guid id = new Guid(reader.ReadBytes(16));
                int protocol = reader.ReadUInt16();
                int port = reader.ReadUInt16();
                int players = reader.ReadByte();
                int capacity = reader.ReadByte();
                int flags = reader.ReadByte();
                string name = ReadText(reader, MaxNameBytes);
                string map = ReadText(reader, MaxMapBytes);
                if (id == Guid.Empty || protocol == 0 || port == 0 || capacity < 2 || capacity > 10 ||
                    players < 1 || players > capacity || flags > 1 || !ValidName(name) ||
                    !ValidMap(map) || stream.Position != stream.Length) return false;
                server = new Cs2LanServer(id.ToString("N"), name, sender.ToString(), port,
                    map, players, capacity, flags == 1, protocol == protocolVersion, (int)(now - sentAt));
                return true;
            }
        }
        catch (IOException) { return false; }
        catch (ArgumentException) { return false; }
    }

    private static void WriteText(BinaryWriter writer, string value)
    {
        byte[] bytes = StrictUtf8.GetBytes(value);
        writer.Write((byte)bytes.Length);
        writer.Write(bytes);
    }

    private static string ReadText(BinaryReader reader, int maximumBytes)
    {
        int length = reader.ReadByte();
        if (length == 0 || length > maximumBytes) throw new InvalidDataException("Invalid discovery string.");
        byte[] bytes = reader.ReadBytes(length);
        if (bytes.Length != length) throw new EndOfStreamException();
        return StrictUtf8.GetString(bytes);
    }

    private static bool ValidName(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > Cs2LanHostOptions.MaxServerNameLength) return false;
        foreach (char character in value)
            if (char.IsControl(character) || character == '<' || character == '>') return false;
        try { return StrictUtf8.GetByteCount(value) <= MaxNameBytes; }
        catch (ArgumentException) { return false; }
    }

    private static bool ValidMap(string map)
    {
        return map == "fy_2000" || map == "de_dust2" || map == "de_inferno" || map == "de_nuke";
    }

    private static bool IsUnicast(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork) return false;
        byte[] bytes = address.GetAddressBytes();
        return bytes[0] != 0 && bytes[0] < 224 && !address.Equals(IPAddress.Broadcast);
    }

    private static void RemoveOldQueries(Dictionary<Guid, long> queries, long now)
    {
        var expired = new List<Guid>();
        foreach (var pair in queries)
            if (now - pair.Value > ReplyWindowMs) expired.Add(pair.Key);
        foreach (var key in expired) queries.Remove(key);
    }

    private static long Now() { return (long)(Stopwatch.GetTimestamp() * (1000.0 / Stopwatch.Frequency)); }

    private static string ErrorText(Exception error)
    {
        string text = error.Message.Replace('\r', ' ').Replace('\n', ' ');
        return text.Length <= 180 ? text : text.Substring(0, 180);
    }
}
