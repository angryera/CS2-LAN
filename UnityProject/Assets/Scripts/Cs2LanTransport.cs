using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using UnityEngine;

/// <summary>
/// A small LAN-only, length-prefixed TCP transport. Socket work stays on
/// background threads; Unity-facing events are delivered from Update.
/// </summary>
[DisallowMultipleComponent]
public sealed class Cs2LanTransport : MonoBehaviour
{
    public const int DefaultPort = 27015;
    public const int MaxPacketBytes = 64 * 1024;

    private const int MaxQueuedBytesPerPeer = 4 * 1024 * 1024;
    private const int MaxPendingInboundBytes = 8 * 1024 * 1024;
    private const int ConnectTimeoutMilliseconds = 5000;

    private enum TransportMode { None, Host, Client }

    private sealed class Peer
    {
        public readonly int Id;
        public readonly TcpClient Client;
        public readonly NetworkStream Stream;
        public readonly object QueueGate = new object();
        public readonly Queue<byte[]> Outgoing = new Queue<byte[]>();
        public int QueuedBytes;
        public bool Closed;
        public bool CloseAfterSend;

        public Peer(int id, TcpClient client)
        {
            Id = id;
            Client = client;
            Client.NoDelay = true;
            Stream = client.GetStream();
        }

        public void Close()
        {
            lock (QueueGate)
            {
                if (Closed) return;
                Closed = true;
                Outgoing.Clear();
                QueuedBytes = 0;
                Monitor.PulseAll(QueueGate);
            }
            Client.Close();
        }
    }

    private struct DispatchItem
    {
        public int Generation;
        public Action Callback;
        public int PayloadBytes;
    }

    public static Cs2LanTransport Instance { get; private set; }

    private readonly object stateGate = new object();
    private readonly object dispatchGate = new object();
    private readonly Dictionary<int, Peer> peers = new Dictionary<int, Peer>();
    private readonly Queue<DispatchItem> dispatch = new Queue<DispatchItem>();
    private int pendingInboundBytes;
    private TransportMode mode;
    private TcpListener listener;
    private TcpClient pendingClient;
    private Peer serverPeer;
    private int generation;
    private int nextPeerId = 1;
    private int port;

    public event Action<int> PeerConnected;
    public event Action<int> PeerDisconnected;
    public event Action<int, byte[]> PacketReceived;
    public event Action<string> Error;

    public bool IsHost
    {
        get { lock (stateGate) return mode == TransportMode.Host; }
    }

    public bool IsClient
    {
        get { lock (stateGate) return mode == TransportMode.Client; }
    }

    public bool IsConnected
    {
        get
        {
            lock (stateGate)
                return mode == TransportMode.Host && listener != null ||
                    mode == TransportMode.Client && serverPeer != null;
        }
    }

    /// <summary>The active listening or destination port, or zero when idle.</summary>
    public int Port
    {
        get { lock (stateGate) return port; }
    }

    public static Cs2LanTransport EnsureInstance()
    {
        if (Instance != null) return Instance;
        GameObject root = new GameObject("CS2 LAN Transport");
        return root.AddComponent<Cs2LanTransport>();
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

    private void Update()
    {
        while (true)
        {
            DispatchItem item;
            lock (dispatchGate)
            {
                if (dispatch.Count == 0) break;
                item = dispatch.Dequeue();
                pendingInboundBytes -= item.PayloadBytes;
            }
            int currentGeneration;
            lock (stateGate) currentGeneration = generation;
            if (item.Generation != currentGeneration) continue;
            try { item.Callback(); }
            catch (Exception exception) { Debug.LogException(exception, this); }
        }
    }

    public void StartHost(int listenPort = DefaultPort)
    {
        Disconnect();
        if (!ValidPort(listenPort))
        {
            QueueCurrentError("LAN port must be between 1 and 65535.");
            return;
        }

        TcpListener nextListener = null;
        try
        {
            nextListener = new TcpListener(IPAddress.Any, listenPort);
            nextListener.Start();
        }
        catch (Exception exception)
        {
            if (nextListener != null) nextListener.Stop();
            string reason = exception.Message;
            if (exception is SocketException socketError)
            {
                if (socketError.SocketErrorCode == SocketError.AddressAlreadyInUse)
                    reason = "The game port is already in use. Close another local server or copy of CS2, then try again.";
                else if (socketError.SocketErrorCode == SocketError.AccessDenied)
                    reason = "Windows blocked the game port. Check private-network permissions or close another local server, then try again.";
            }
            QueueCurrentError("Could not start LAN host: " + reason);
            return;
        }

        int epoch;
        lock (stateGate)
        {
            mode = TransportMode.Host;
            listener = nextListener;
            port = listenPort;
            epoch = generation;
        }
        StartBackgroundThread(() => AcceptLoop(nextListener, epoch), "CS2 LAN accept");
    }

    public void Connect(string address, int destinationPort = DefaultPort)
    {
        Disconnect();
        if (string.IsNullOrWhiteSpace(address) || !ValidPort(destinationPort))
        {
            QueueCurrentError("Enter a LAN address and a port between 1 and 65535.");
            return;
        }

        int epoch;
        lock (stateGate)
        {
            mode = TransportMode.Client;
            port = destinationPort;
            epoch = generation;
        }
        string target = address.Trim();
        StartBackgroundThread(() => ConnectLoop(target, destinationPort, epoch),
            "CS2 LAN connect");
    }

    /// <summary>Close the current session. A local disconnect raises no peer event.</summary>
    public void Disconnect()
    {
        TcpListener oldListener;
        TcpClient oldPending;
        Peer oldServer;
        List<Peer> oldPeers;
        lock (stateGate)
        {
            generation++;
            oldListener = listener;
            oldPending = pendingClient;
            oldServer = serverPeer;
            oldPeers = new List<Peer>(peers.Values);
            listener = null;
            pendingClient = null;
            serverPeer = null;
            peers.Clear();
            mode = TransportMode.None;
            port = 0;
            nextPeerId = 1;
        }
        if (oldListener != null) oldListener.Stop();
        if (oldPending != null) oldPending.Close();
        if (oldServer != null) oldServer.Close();
        foreach (Peer peer in oldPeers) peer.Close();
    }

    public void SendToServer(byte[] packet)
    {
        Peer target;
        int epoch;
        lock (stateGate)
        {
            target = mode == TransportMode.Client ? serverPeer : null;
            epoch = generation;
        }
        if (target != null) QueuePacket(target, packet, epoch);
    }

    public void SendToPeer(int peerId, byte[] packet)
    {
        Peer target = null;
        int epoch;
        lock (stateGate)
        {
            if (mode == TransportMode.Host) peers.TryGetValue(peerId, out target);
            epoch = generation;
        }
        if (target != null) QueuePacket(target, packet, epoch);
    }

    /// <summary>Close one hosted peer, for example when the LAN lobby is full.</summary>
    public void DisconnectPeer(int peerId)
    {
        Peer target;
        int epoch;
        lock (stateGate)
        {
            if (mode != TransportMode.Host || !peers.TryGetValue(peerId, out target))
                return;
            epoch = generation;
        }
        DropPeer(target, epoch);
    }

    /// <summary>Send the final reason before closing; an immediate close discards queued bytes.</summary>
    public void DisconnectPeerAfterSend(int peerId, byte[] finalPacket)
    {
        Peer target;
        int epoch;
        lock (stateGate)
        {
            if (mode != TransportMode.Host || !peers.TryGetValue(peerId, out target))
                return;
            epoch = generation;
        }
        QueuePacket(target, finalPacket, epoch, true);
    }

    public void Broadcast(byte[] packet)
    {
        List<Peer> targets;
        int epoch;
        lock (stateGate)
        {
            if (mode != TransportMode.Host) return;
            targets = new List<Peer>(peers.Values);
            epoch = generation;
        }
        foreach (Peer target in targets) QueuePacket(target, packet, epoch);
    }

    private void AcceptLoop(TcpListener activeListener, int epoch)
    {
        while (true)
        {
            TcpClient accepted;
            try { accepted = activeListener.AcceptTcpClient(); }
            catch (SocketException) { return; }
            catch (ObjectDisposedException) { return; }

            IPEndPoint remote = accepted.Client.RemoteEndPoint as IPEndPoint;
            if (remote == null || !IsLanAddress(remote.Address))
            {
                accepted.Close();
                QueueError(epoch, "Rejected a connection from outside the LAN address ranges.");
                continue;
            }

            Peer peer = null;
            lock (stateGate)
            {
                if (generation == epoch && mode == TransportMode.Host &&
                    listener == activeListener)
                {
                    int id = nextPeerId++;
                    peer = new Peer(id, accepted);
                    peers.Add(id, peer);
                }
            }
            if (peer == null)
            {
                accepted.Close();
                return;
            }
            int peerId = peer.Id;
            QueueEvent(epoch, () => PeerConnected?.Invoke(peerId));
            StartPeerWorkers(peer, epoch);
        }
    }

    private void ConnectLoop(string target, int destinationPort, int epoch)
    {
        TcpClient connecting = null;
        try
        {
            IPAddress destination = ResolveLanAddress(target);
            if (destination == null)
                throw new InvalidOperationException("The destination is not a loopback or private LAN IPv4 address.");

            connecting = new TcpClient(AddressFamily.InterNetwork);
            connecting.NoDelay = true;
            lock (stateGate)
            {
                if (generation != epoch || mode != TransportMode.Client)
                {
                    connecting.Close();
                    return;
                }
                pendingClient = connecting;
            }

            IAsyncResult attempt = connecting.BeginConnect(destination,
                destinationPort, null, null);
            try
            {
                if (!attempt.AsyncWaitHandle.WaitOne(ConnectTimeoutMilliseconds))
                    throw new TimeoutException("The LAN host did not respond.");
                connecting.EndConnect(attempt);
            }
            finally { attempt.AsyncWaitHandle.Close(); }

            IPEndPoint remote = connecting.Client.RemoteEndPoint as IPEndPoint;
            if (remote == null || !IsLanAddress(remote.Address))
                throw new InvalidOperationException("The destination is outside the LAN address ranges.");

            Peer peer;
            lock (stateGate)
            {
                if (generation != epoch || mode != TransportMode.Client ||
                    pendingClient != connecting)
                {
                    connecting.Close();
                    return;
                }
                peer = new Peer(0, connecting);
                pendingClient = null;
                serverPeer = peer;
            }
            QueueEvent(epoch, () => PeerConnected?.Invoke(0));
            StartPeerWorkers(peer, epoch);
        }
        catch (Exception exception)
        {
            bool current;
            lock (stateGate)
            {
                current = generation == epoch && mode == TransportMode.Client;
                if (current)
                {
                    if (pendingClient == connecting) pendingClient = null;
                    mode = TransportMode.None;
                    port = 0;
                }
            }
            if (connecting != null) connecting.Close();
            if (current) QueueError(epoch, "Could not connect to LAN host: " + exception.Message);
        }
    }

    private void StartPeerWorkers(Peer peer, int epoch)
    {
        StartBackgroundThread(() => ReadLoop(peer, epoch), "CS2 LAN read " + peer.Id);
        StartBackgroundThread(() => WriteLoop(peer, epoch), "CS2 LAN write " + peer.Id);
    }

    private void ReadLoop(Peer peer, int epoch)
    {
        byte[] header = new byte[4];
        try
        {
            while (ReadExactly(peer.Stream, header, header.Length))
            {
                int length = (header[0] << 24) | (header[1] << 16) |
                    (header[2] << 8) | header[3];
                if (length < 0 || length > MaxPacketBytes)
                    throw new InvalidDataException("LAN packet exceeds 64 KiB.");
                byte[] packet = new byte[length];
                if (!ReadExactly(peer.Stream, packet, length)) break;
                int sender = peer.Id;
                if (!QueueInbound(epoch, sender, packet))
                    throw new InvalidDataException("Too many LAN packets are waiting for the game loop.");
            }
        }
        catch (InvalidDataException exception) { QueueError(epoch, exception.Message); }
        catch (IOException) { }
        catch (SocketException) { }
        catch (ObjectDisposedException) { }
        finally { DropPeer(peer, epoch); }
    }

    private void WriteLoop(Peer peer, int epoch)
    {
        try
        {
            while (true)
            {
                byte[] frame;
                lock (peer.QueueGate)
                {
                    while (!peer.Closed && !peer.CloseAfterSend && peer.Outgoing.Count == 0)
                        Monitor.Wait(peer.QueueGate);
                    if (peer.Closed || peer.CloseAfterSend && peer.Outgoing.Count == 0) return;
                    frame = peer.Outgoing.Dequeue();
                    peer.QueuedBytes -= frame.Length;
                }
                peer.Stream.Write(frame, 0, frame.Length);
            }
        }
        catch (IOException) { }
        catch (SocketException) { }
        catch (ObjectDisposedException) { }
        finally { DropPeer(peer, epoch); }
    }

    private static bool ReadExactly(NetworkStream stream, byte[] buffer, int length)
    {
        int read = 0;
        while (read < length)
        {
            int count = stream.Read(buffer, read, length - read);
            if (count == 0) return false;
            read += count;
        }
        return true;
    }

    private void QueuePacket(Peer peer, byte[] packet, int epoch, bool closeAfterSend = false)
    {
        if (packet == null || packet.Length > MaxPacketBytes)
        {
            QueueError(epoch, "LAN packets must contain at most 64 KiB.");
            return;
        }

        int length = packet.Length;
        byte[] frame = new byte[length + 4];
        frame[0] = (byte)(length >> 24);
        frame[1] = (byte)(length >> 16);
        frame[2] = (byte)(length >> 8);
        frame[3] = (byte)length;
        Buffer.BlockCopy(packet, 0, frame, 4, length);

        bool overflow = false;
        lock (peer.QueueGate)
        {
            if (peer.Closed || peer.CloseAfterSend) return;
            if (peer.QueuedBytes + frame.Length > MaxQueuedBytesPerPeer)
                overflow = true;
            else
            {
                peer.Outgoing.Enqueue(frame);
                peer.QueuedBytes += frame.Length;
                peer.CloseAfterSend = closeAfterSend;
                Monitor.Pulse(peer.QueueGate);
            }
        }
        if (overflow)
        {
            QueueError(epoch, "A LAN peer could not keep up with outgoing packets.");
            DropPeer(peer, epoch);
        }
    }

    private void DropPeer(Peer peer, int epoch)
    {
        bool removed = false;
        lock (stateGate)
        {
            if (generation == epoch && mode == TransportMode.Host)
            {
                Peer registered;
                if (peers.TryGetValue(peer.Id, out registered) && registered == peer)
                {
                    peers.Remove(peer.Id);
                    removed = true;
                }
            }
            else if (generation == epoch && mode == TransportMode.Client &&
                serverPeer == peer)
            {
                serverPeer = null;
                removed = true;
            }
        }
        peer.Close();
        if (removed)
        {
            int peerId = peer.Id;
            QueueEvent(epoch, () => PeerDisconnected?.Invoke(peerId));
        }
    }

    private void QueueCurrentError(string message)
    {
        int epoch;
        lock (stateGate) epoch = generation;
        QueueError(epoch, message);
    }

    private void QueueError(int epoch, string message)
    {
        QueueEvent(epoch, () => Error?.Invoke(message));
    }

    private void QueueEvent(int epoch, Action callback)
    {
        lock (dispatchGate)
            dispatch.Enqueue(new DispatchItem { Generation = epoch, Callback = callback });
    }

    private bool QueueInbound(int epoch, int sender, byte[] packet)
    {
        lock (dispatchGate)
        {
            if (pendingInboundBytes + packet.Length > MaxPendingInboundBytes)
                return false;
            pendingInboundBytes += packet.Length;
            dispatch.Enqueue(new DispatchItem
            {
                Generation = epoch,
                Callback = () => PacketReceived?.Invoke(sender, packet),
                PayloadBytes = packet.Length
            });
            return true;
        }
    }

    private static void StartBackgroundThread(ThreadStart action, string name)
    {
        Thread worker = new Thread(action) { IsBackground = true, Name = name };
        worker.Start();
    }

    private static bool ValidPort(int value) { return value >= 1 && value <= 65535; }

    private static IPAddress ResolveLanAddress(string name)
    {
        IPAddress parsed;
        return IPAddress.TryParse(name, out parsed) && IsLanAddress(parsed)
            ? parsed : null;
    }

    private static bool IsLanAddress(IPAddress address)
    {
        if (address == null || address.AddressFamily != AddressFamily.InterNetwork)
            return false;
        byte[] octets = address.GetAddressBytes();
        return octets[0] == 10 ||
            octets[0] == 127 ||
            octets[0] == 169 && octets[1] == 254 ||
            octets[0] == 172 && octets[1] >= 16 && octets[1] <= 31 ||
            octets[0] == 192 && octets[1] == 168;
    }

    private void OnApplicationQuit() { Disconnect(); }

    private void OnDestroy()
    {
        if (Instance != this) return;
        Disconnect();
        Instance = null;
    }
}
