using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

/// <summary>Checks that a joining client's knife packet reaches host damage.</summary>
public static class Cs2LanKnifeProbe
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance |
        BindingFlags.NonPublic;
    private static int assertions;

    [MenuItem("Tools/CS2/Validate LAN Knife")]
    public static void RunBatch()
    {
        assertions = 0;
        GameObject fixture = new GameObject("LAN knife probe");
        fixture.SetActive(false);
        Cs2LocalMatch previousMatch = Cs2LocalMatch.Instance;
        Cs2LanTransport transport = null;
        try
        {
            Cs2LocalMatch match = fixture.AddComponent<Cs2LocalMatch>();
            typeof(Cs2LocalMatch).GetProperty("Instance").GetSetMethod(true)
                .Invoke(null, new object[] { match });
            transport = fixture.AddComponent<Cs2LanTransport>();
            Cs2LanSession session = fixture.AddComponent<Cs2LanSession>();
            CheckClientKnifePacket(session, match, transport);
            transport.Disconnect();
            CheckHostKnifeDamage(match);
            Debug.Log("CS2 LAN knife probe PASS: " + assertions +
                " assertions; client packet, accepted host light/heavy knife damage.");
        }
        finally
        {
            if (transport != null) transport.Disconnect();
            UnityEngine.Object.DestroyImmediate(fixture);
            typeof(Cs2LocalMatch).GetProperty("Instance").GetSetMethod(true)
                .Invoke(null, new object[] { previousMatch });
        }
    }

    private static void CheckClientKnifePacket(Cs2LanSession session,
        Cs2LocalMatch match, Cs2LanTransport transport)
    {
        TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        TcpClient receiver = null;
        try
        {
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            transport.Connect("127.0.0.1", port);
            Stopwatch timeout = Stopwatch.StartNew();
            while (!listener.Pending() && timeout.ElapsedMilliseconds < 3000)
                Thread.Sleep(5);
            Require(listener.Pending(), "client transport did not connect");
            receiver = listener.AcceptTcpClient();
            timeout.Restart();
            while (!transport.IsConnected && timeout.ElapsedMilliseconds < 3000)
                Thread.Sleep(5);
            Require(transport.IsConnected, "client transport was not ready");
            Set(session, "transport", transport);
            Set(session, "match", match);
            Set(session, "joining", true);
            Set(session, "ready", true);
            session.SendShot(new Cs2WeaponShot
            {
                WeaponId = "weapon_knife",
                SecondaryAction = true,
                InputSequence = 37,
                FireTime = Time.time
            }, new Vector3(0f, 1.58f, 0f), Vector3.forward, Vector3.up);

            NetworkStream stream = receiver.GetStream();
            stream.ReadTimeout = 3000;
            byte[] header = ReadExactly(stream, 4);
            int length = (header[0] << 24) | (header[1] << 16) |
                (header[2] << 8) | header[3];
            Require(length > 0 && length <= Cs2LanTransport.MaxPacketBytes,
                "client knife packet had an invalid frame length");
            using (MemoryStream payload = new MemoryStream(ReadExactly(stream, length)))
            using (BinaryReader reader = new BinaryReader(payload, Encoding.UTF8))
            {
                Require(reader.ReadByte() == 4 && reader.ReadUInt32() == 37,
                    "client knife input was not sent as a shot");
                for (int i = 0; i < 9; i++) reader.ReadSingle();
                int weaponBytes = reader.ReadUInt16();
                string weaponId = Encoding.UTF8.GetString(reader.ReadBytes(weaponBytes));
                Require(weaponId == "weapon_knife" && reader.ReadBoolean(),
                    "client knife packet lost weapon or heavy-attack mode");
                reader.ReadUInt32(); // action sequence
                reader.ReadUInt32(); // last host snapshot seen
                float renderedHostTime = reader.ReadSingle();
                float fireTime = reader.ReadSingle();
                Require(!float.IsNaN(renderedHostTime) &&
                    !float.IsInfinity(renderedHostTime) &&
                    !float.IsNaN(fireTime) && !float.IsInfinity(fireTime),
                    "client knife packet lost its render or fire timestamp");
                Require(payload.Position == payload.Length,
                    "client knife packet had unexpected trailing data");
            }
        }
        finally
        {
            Set(session, "joining", false);
            Set(session, "ready", false);
            if (receiver != null) receiver.Close();
            listener.Stop();
        }
    }

    private static void CheckHostKnifeDamage(Cs2LocalMatch match)
    {
        GameObject attackerObject = new GameObject("knife attacker");
        GameObject victimObject = new GameObject("knife victim");
        try
        {
            Vector3 arena = new Vector3(1000f, 1000f, 1000f);
            attackerObject.transform.position = arena;
            Cs2Bot attacker = attackerObject.AddComponent<Cs2Bot>();
            if (attacker.Body == null) Invoke(attacker, "Awake");
            attacker.Body.Configure("ATTACKER", Cs2MatchTeam.Terrorists, false);
            attacker.Body.ResetVitals(100, 0, false);
            victimObject.transform.position = arena + Vector3.forward;
            Cs2Damageable victim = victimObject.AddComponent<Cs2Damageable>();
            victim.Configure("VICTIM", Cs2MatchTeam.CounterTerrorists, false);
            victim.ResetVitals(100, 0, false);
            CapsuleCollider target = victimObject.AddComponent<CapsuleCollider>();
            target.center = Vector3.up;
            target.height = 1.6f;
            target.radius = 0.25f;

            Type recordType = typeof(Cs2LocalMatch).GetNestedType(
                "LanPlayerRecord", BindingFlags.NonPublic);
            object record = Activator.CreateInstance(recordType, true);
            recordType.GetField("Id").SetValue(record, 7);
            recordType.GetField("Avatar").SetValue(record, attacker);
            recordType.GetField("NetworkPosition").SetValue(record, arena);
            recordType.GetField("WeaponId").SetValue(record, "weapon_knife");
            recordType.GetField("LastShotTime").SetValue(record,
                float.NegativeInfinity);
            IList players = (IList)Get(match, "lanPlayers");
            players.Add(record);
            Set(match, "lanHost", true);
            typeof(Cs2LocalMatch).GetProperty("ShotsCount")
                .GetSetMethod(true).Invoke(match, new object[] { true });
            Vector3 eye = arena + Vector3.up * 1.58f;
            Require(match.FireLanShot(7, 1, eye, Vector3.forward,
                Vector3.up, "weapon_knife", false, 1),
                "host rejected a valid light knife attack");
            Require(victim.Health < 100,
                "accepted light knife attack did not damage a nearby opponent");

            victim.ResetVitals(100, 0, false);
            recordType.GetField("LastShotTime").SetValue(record,
                float.NegativeInfinity);
            recordType.GetField("LastClientShotTime").SetValue(record,
                float.NegativeInfinity);
            Require(match.FireLanShot(7, 2, eye, Vector3.forward,
                Vector3.up, "weapon_knife", true, 2),
                "host rejected a valid heavy knife attack");
            Require(victim.Health < 100 && victim.Health <
                Cs2Damageable.MaxHealth - 40,
                "accepted heavy knife attack did not use its stronger damage");
        }
        finally
        {
            ((IList)Get(match, "lanPlayers")).Clear();
            Set(match, "lanHost", false);
            typeof(Cs2LocalMatch).GetProperty("ShotsCount")
                .GetSetMethod(true).Invoke(match, new object[] { false });
            UnityEngine.Object.DestroyImmediate(attackerObject);
            UnityEngine.Object.DestroyImmediate(victimObject);
        }
    }

    private static byte[] ReadExactly(Stream stream, int length)
    {
        byte[] bytes = new byte[length];
        int offset = 0;
        while (offset < length)
        {
            int count = stream.Read(bytes, offset, length - offset);
            if (count == 0) throw new EndOfStreamException("Knife packet ended early.");
            offset += count;
        }
        return bytes;
    }

    private static object Get(object target, string field) =>
        target.GetType().GetField(field, PrivateInstance).GetValue(target);
    private static void Set(object target, string field, object value) =>
        target.GetType().GetField(field, PrivateInstance).SetValue(target, value);
    private static void Invoke(object target, string method, params object[] args) =>
        target.GetType().GetMethod(method, PrivateInstance).Invoke(target, args);
    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("LAN knife probe: " + message);
        assertions++;
    }
}
