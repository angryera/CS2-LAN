using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using UnityEditor;
using UnityEngine;

/// <summary>Actual UDP loopback checks; no scene or live LAN port is changed.</summary>
public static class Cs2LanDiscoveryVerification
{
    [MenuItem("Tools/CS2 Viewer/Verify LAN Discovery")]
    public static void Verify()
    {
        try
        {
            VerifyHostBrowserLifecycle();
            VerifyUntrustedReplies();
            VerifyMultipleReplyAddresses();
            UnityEngine.Debug.Log("CS2 Viewer: LAN discovery verification passed (UDP loopback, metadata updates, protocol compatibility, packet validation, refresh, expiry, cancellation, socket reuse, multiple-address deduplication and failover).");
        }
        catch (Exception error)
        {
            UnityEngine.Debug.LogException(error);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            else throw;
        }
    }

    private static void VerifyHostBrowserLifecycle()
    {
        int port = ReservePort();
        using (var host = new Backend(port, Cs2LanSession.ProtocolVersion))
        using (var browser = new Backend(port, Cs2LanSession.ProtocolVersion))
        {
            host.Call("Advertise", "Loopback test", "de_dust2", 27115, 2, 2, true);
            browser.Call("StartBrowsing");
            Wait(() => browser.Read().Count == 1, 5000, "A live loopback host was not discovered.");
            Cs2LanServer found = browser.Read()[0];
            string identity = found.Id;
            Require(found.Name == "Loopback test" && found.Address == "127.0.0.1" &&
                found.Port == 27115 && found.Map == "de_dust2" && found.Players == 2 &&
                found.MaxPlayers == 2 && found.FriendlyFire && found.IsFull &&
                found.IsCompatible && found.PingMilliseconds >= 0,
                "Advertisement fields, actual response address, or measured ping did not match.");

            host.Call("Advertise", "Updated host", "de_nuke", 27115, 1, 4, false);
            Wait(() => browser.Read().Count == 1 && browser.Read()[0].Name == "Updated host",
                5000, "Updated host metadata was not discovered.");
            found = browser.Read()[0];
            Require(found.Id == identity && found.Map == "de_nuke" && found.Players == 1 &&
                found.MaxPlayers == 4 && !found.FriendlyFire && !found.IsFull,
                "A host update changed identity or left stale metadata.");

            host.Call("StopAdvertising");
            Wait(() => browser.Read().Count == 0, 10000, "Stopped hosts did not expire from the browser.");
            host.Call("Advertise", new string('\u754c', Cs2LanHostOptions.MaxServerNameLength),
                "fy_2000", 27115, 1, 10, false);
            browser.Call("Refresh");
            Wait(() => browser.Read().Count == 1, 5000, "The discovery socket could not be reused or a valid UTF-8 name was rejected.");
            browser.Call("StopBrowsing");
            Require(browser.Read().Count == 0, "Stopping browsing did not clear its results.");
            Thread.Sleep(100);
            Require(browser.Read().Count == 0, "A cancelled browser published a stale callback.");
            host.Call("StopAdvertising");
            browser.Call("Refresh");
            Thread.Sleep(100);
            Require(browser.Read().Count == 0, "Refresh accepted stale replies from an earlier query generation.");
            host.Call("Advertise", "Invalid capacity", "de_dust2", 27115, 11, 10, false);
            host.Read();
            Require(host.Status.Contains("invalid server settings"), "Invalid host settings did not surface an error.");
        }
        using (var reuse = new UdpClient(new IPEndPoint(IPAddress.Loopback, port)))
            Require(reuse.Client.LocalEndPoint != null, "Disposal leaked the listening socket.");
    }

    private static void VerifyUntrustedReplies()
    {
        int port = ReservePort();
        using (var fakeHost = new UdpClient(new IPEndPoint(IPAddress.Loopback, port)))
        using (var browser = new Backend(port, Cs2LanSession.ProtocolVersion))
        {
            fakeHost.Client.ReceiveTimeout = 3000;
            browser.Call("StartBrowsing");
            IPEndPoint client = new IPEndPoint(IPAddress.Any, 0);
            byte[] query = fakeHost.Receive(ref client);
            Require(query.Length == 30, "Unexpected query size.");
            Guid identity = Guid.NewGuid();
            byte[] valid = Reply(query, identity, Cs2LanSession.ProtocolVersion + 1, 27015, 1, 2, 0, "Other version", "de_dust2");
            var invalid = new List<byte[]>();
            byte[] badMagic = (byte[])valid.Clone(); badMagic[0] ^= 1; invalid.Add(badMagic);
            byte[] badSchema = (byte[])valid.Clone(); badSchema[4] = 9; invalid.Add(badSchema);
            byte[] badNonce = (byte[])valid.Clone(); badNonce[6] ^= 1; invalid.Add(badNonce);
            byte[] badTimestamp = (byte[])valid.Clone(); badTimestamp[22] ^= 1; invalid.Add(badTimestamp);
            byte[] trailing = new byte[valid.Length + 1]; Array.Copy(valid, trailing, valid.Length); invalid.Add(trailing);
            invalid.Add(new byte[257]);
            invalid.Add(new byte[] { 1, 2, 3 });
            invalid.Add(Reply(query, Guid.Empty, 2, 27015, 1, 2, 0, "Empty identity", "de_dust2"));
            invalid.Add(Reply(query, identity, 2, 0, 1, 2, 0, "Bad port", "de_dust2"));
            invalid.Add(Reply(query, identity, 2, 27015, 0, 2, 0, "No host", "de_dust2"));
            invalid.Add(Reply(query, identity, 2, 27015, 3, 2, 0, "Bad count", "de_dust2"));
            invalid.Add(Reply(query, identity, 2, 27015, 1, 11, 0, "Bad capacity", "de_dust2"));
            invalid.Add(Reply(query, identity, 2, 27015, 1, 2, 2, "Bad flags", "de_dust2"));
            invalid.Add(Reply(query, identity, 2, 27015, 1, 2, 0, "<size=200>Bad name", "de_dust2"));
            invalid.Add(Reply(query, identity, 2, 27015, 1, 2, 0, "Bad map", "../other"));
            byte[] invalidUtf8 = (byte[])valid.Clone(); invalidUtf8[54] = 255; invalid.Add(invalidUtf8);
            foreach (byte[] packet in invalid) fakeHost.Send(packet, packet.Length, client);
            Thread.Sleep(150);
            Require(browser.Read().Count == 0, "Malformed, unsolicited, or replay-mismatched data entered the browser.");

            fakeHost.Send(valid, valid.Length, client);
            fakeHost.Send(valid, valid.Length, client);
            Wait(() => browser.Read().Count == 1, 1000, "A valid reply was rejected after malformed traffic.");
            Cs2LanServer server = browser.Read()[0];
            Require(!server.IsCompatible && server.Id == identity.ToString("N") &&
                server.Address == "127.0.0.1", "Incompatible servers or actual sender addresses were misclassified.");
            Thread.Sleep(100);
            Require(browser.Read().Count == 1, "Duplicate replies created duplicate server rows.");
        }
    }

    private static void VerifyMultipleReplyAddresses()
    {
        int port = ReservePort();
        using (var primary = new UdpClient(new IPEndPoint(IPAddress.Loopback, port)))
        using (var second = new UdpClient(new IPEndPoint(IPAddress.Parse("127.0.0.2"), port)))
        using (var third = new UdpClient(new IPEndPoint(IPAddress.Parse("127.0.0.3"), port)))
        using (var browser = new Backend(port, Cs2LanSession.ProtocolVersion))
        {
            primary.Client.ReceiveTimeout = 3000;
            browser.Call("StartBrowsing");
            IPEndPoint client = new IPEndPoint(IPAddress.Any, 0);
            byte[] query = primary.Receive(ref client);
            Guid identity = Guid.NewGuid();
            byte[] packet = Reply(query, identity, Cs2LanSession.ProtocolVersion,
                27015, 1, 2, 0, "One host, several interfaces", "de_dust2");
            second.Send(packet, packet.Length, client);
            Wait(() => browser.Read().Count == 1, 1000, "The initial address was not discovered.");
            Require(browser.Read()[0].Address == "127.0.0.2", "The initial address was not the actual reply source.");
            third.Send(packet, packet.Length, client);
            Thread.Sleep(100);
            Require(browser.Read().Count == 1 && browser.Read()[0].Address == "127.0.0.2",
                "One host created duplicate rows or changed its working address when another interface replied.");

            primary.Send(packet, packet.Length, client);
            Wait(() => browser.Read().Count == 1 && browser.Read()[0].Address == "127.0.0.1",
                1000, "The local host did not prefer its canonical loopback reply.");
            third.Send(packet, packet.Length, client);
            Thread.Sleep(100);
            Require(browser.Read().Count == 1 && browser.Read()[0].Address == "127.0.0.1",
                "A later interface reply replaced a working canonical loopback endpoint.");

            // Keep one alternate address responding while the preferred path
            // disappears. The row and stable identity survive the route change.
            Stopwatch fallback = Stopwatch.StartNew();
            while (browser.Read()[0].Address != "127.0.0.2" && fallback.ElapsedMilliseconds < 7500)
            {
                query = primary.Receive(ref client);
                packet = Reply(query, identity, Cs2LanSession.ProtocolVersion,
                    27015, 1, 2, 0, "One host, several interfaces", "de_dust2");
                second.Send(packet, packet.Length, client);
                Thread.Sleep(100);
                Require(browser.Read().Count == 1, "An interface change removed or duplicated a live host.");
            }
            Require(browser.Read()[0].Address == "127.0.0.2" && browser.Read()[0].Id == identity.ToString("N"),
                "The browser did not switch to a responding alternate address with the same identity.");

            query = primary.Receive(ref client);
            packet = Reply(query, identity, Cs2LanSession.ProtocolVersion,
                27015, 2, 2, 1, "Recovered local host", "de_nuke");
            primary.Send(packet, packet.Length, client);
            Wait(() => browser.Read().Count == 1 && browser.Read()[0].Address == "127.0.0.1",
                1000, "The preferred address did not recover.");
            Require(browser.Read()[0].Name == "Recovered local host" && browser.Read()[0].IsFull &&
                browser.Read()[0].FriendlyFire && browser.Read()[0].Map == "de_nuke",
                "Endpoint recovery retained stale advertisement metadata.");

            byte[] otherPort = Reply(query, identity, Cs2LanSession.ProtocolVersion,
                27017, 1, 2, 0, "Recovered local host", "de_nuke");
            byte[] otherIdentity = Reply(query, Guid.NewGuid(), Cs2LanSession.ProtocolVersion,
                27015, 1, 2, 0, "Recovered local host", "de_nuke");
            primary.Send(otherPort, otherPort.Length, client);
            primary.Send(otherIdentity, otherIdentity.Length, client);
            Wait(() => browser.Read().Count == 3, 1000,
                "Deduplication merged distinct host identities or gameplay ports.");
        }
    }

    private static byte[] Reply(byte[] query, Guid id, int protocol, int port,
        int players, int capacity, int flags, string name, string map)
    {
        using (var stream = new MemoryStream())
        using (var writer = new BinaryWriter(stream, Encoding.UTF8))
        {
            byte[] header = (byte[])query.Clone();
            header[5] = 2;
            writer.Write(header);
            writer.Write(id.ToByteArray());
            writer.Write((ushort)protocol);
            writer.Write((ushort)port);
            writer.Write((byte)players);
            writer.Write((byte)capacity);
            writer.Write((byte)flags);
            byte[] nameBytes = Encoding.UTF8.GetBytes(name);
            byte[] mapBytes = Encoding.UTF8.GetBytes(map);
            writer.Write((byte)nameBytes.Length); writer.Write(nameBytes);
            writer.Write((byte)mapBytes.Length); writer.Write(mapBytes);
            return stream.ToArray();
        }
    }

    private sealed class Backend : IDisposable
    {
        private readonly object instance;
        private readonly Type type;
        public string Status { get; private set; }

        public Backend(int port, int protocol)
        {
            type = typeof(Cs2LanDiscovery).Assembly.GetType("Cs2LanDiscoveryBackend", true);
            instance = Activator.CreateInstance(type, new object[] { port, protocol, true });
        }

        public object Call(string name, params object[] args)
        {
            try { return type.GetMethod(name).Invoke(instance, args); }
            catch (TargetInvocationException error) { throw error.InnerException ?? error; }
        }

        public IReadOnlyList<Cs2LanServer> Read()
        {
            object[] args = { null, null };
            Call("TryRead", args);
            Status = (string)args[1];
            return (IReadOnlyList<Cs2LanServer>)args[0];
        }

        public void Dispose() { ((IDisposable)instance).Dispose(); }
    }

    private static int ReservePort()
    {
        using (var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
            return ((IPEndPoint)socket.Client.LocalEndPoint).Port;
    }

    private static void Wait(Func<bool> condition, int milliseconds, string failure)
    {
        Stopwatch clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.ElapsedMilliseconds >= milliseconds) throw new InvalidOperationException(failure);
            Thread.Sleep(20);
        }
    }

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
