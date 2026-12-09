#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>Exercises real framed TCP buy packets against a Play-mode LAN host.</summary>
public sealed class Cs2LanBuySocketPlayProbe : MonoBehaviour
{
    private const string ArmKey = "Cs2.LanBuySocketPlayProbe.Armed";
    private const float PacketTimeout = 8f;
    private static double armedAt;
    private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
    private TcpClient peer;
    private NetworkStream stream;
    private byte[] packet;
    private int assertions;

    [MenuItem("Tools/CS2 Viewer/Probe LAN Buy Socket")]
    public static void RunBatch()
    {
        SessionState.SetBool(ArmKey, true);
        EditorSceneManager.OpenScene("Assets/Scenes/de_dust2.unity");
        EditorApplication.EnterPlaymode();
    }

    [InitializeOnLoadMethod]
    private static void ArmWatchdog()
    {
        if (!SessionState.GetBool(ArmKey, false)) return;
        armedAt = EditorApplication.timeSinceStartup;
        EditorApplication.update -= Watchdog;
        EditorApplication.update += Watchdog;
    }

    private static void Watchdog()
    {
        if (!SessionState.GetBool(ArmKey, false))
        {
            EditorApplication.update -= Watchdog;
            return;
        }
        if (EditorApplication.timeSinceStartup - armedAt < 150d) return;
        Fail("timed out");
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (SessionState.GetBool(ArmKey, false) &&
            FindObjectOfType<Cs2LanBuySocketPlayProbe>() == null)
            new GameObject("LAN buy socket play probe")
                .AddComponent<Cs2LanBuySocketPlayProbe>();
    }

    private void Start() => StartCoroutine(Run());

    private IEnumerator Run()
    {
        try
        {
            // The map scene needs its navigation and match to initialize first.
            float deadline = Time.realtimeSinceStartup + 100f;
            while ((Cs2LocalMatch.Instance == null ||
                    !Cs2LocalMatch.Instance.IsRunning) &&
                   Time.realtimeSinceStartup < deadline)
                yield return null;
            Check(Cs2LocalMatch.Instance != null &&
                Cs2LocalMatch.Instance.IsRunning, "map match did not start");
            Cs2LocalMatch match = Cs2LocalMatch.Instance;
            Cs2LanSession session = Cs2LanSession.EnsureInstance();
            Check(session != null, "LAN session missing");
            int port = FreePort();
            session.Host(new Cs2LanHostOptions(), port);
            Check(session.IsHost, "LAN host did not start");
            peer = new TcpClient(AddressFamily.InterNetwork);
            peer.NoDelay = true;
            peer.Connect(IPAddress.Loopback, port);
            stream = peer.GetStream();
            stream.ReadTimeout = 2000;
            yield return Expect(1);
            using (BinaryReader welcome = Reader(packet))
            {
                Check(welcome.ReadByte() == 1 &&
                    welcome.ReadByte() == Cs2LanSession.ProtocolVersion &&
                    welcome.ReadInt32() == 1,
                    "welcome or protocol version mismatch");
            }
            Send(2, writer =>
            {
                writer.Write(Cs2LanSession.ProtocolVersion);
                WriteString(writer, UnityEngine.SceneManagement.SceneManager
                    .GetActiveScene().name);
            });
            yield return Expect(7);
            Send(5, writer => writer.Write((byte)Cs2MatchTeam.Terrorists));
            deadline = Time.realtimeSinceStartup + 8f;
            while ((match.LanPlayerCount != 1 ||
                    match.GetLanPlayerState(0).Team !=
                        Cs2MatchTeam.Terrorists ||
                    match.Phase != Cs2RoundPhase.Buy) &&
                   Time.realtimeSinceStartup < deadline)
                yield return null;
            Check(match.LanPlayerCount == 1 &&
                match.GetLanPlayerState(0).Team == Cs2MatchTeam.Terrorists &&
                match.Phase == Cs2RoundPhase.Buy,
                "peer did not become a live T-side buyer");
            int startingMoney = match.GetLanPlayerState(0).Money;
            Check(startingMoney == Cs2LocalMatch.MaxMoney,
                "peer money did not start at match maximum");

            Send(6, writer => WriteString(writer, "weapon_m4a1"));
            yield return WaitFrames(5);
            Check(match.GetLanPlayerState(0).Money == startingMoney,
                "host accepted enemy-team weapon over TCP");

            int akPrice;
            Check(Cs2BuyMenu.TryGetItemPrice("weapon_ak47", out akPrice),
                "AK price unavailable");
            Send(6, writer => WriteString(writer, "weapon_ak47"));
            yield return Expect(9);
            CheckGrant(9, "weapon_ak47", akPrice, startingMoney - akPrice);
            Check(match.GetLanPlayerState(0).Money == startingMoney - akPrice,
                "host buy debit disagreed with TCP grant");
            Send(26, writer => WriteString(writer, "weapon_ak47"));
            yield return Expect(19);
            CheckGrant(19, "weapon_ak47", akPrice, startingMoney);

            // Seed a previous-round loadout; the action itself travels over TCP.
            object record = PlayerRecord(match);
            List<string> snapshot = (List<string>)Field(record, "RebuySnapshot");
            snapshot.Clear();
            snapshot.AddRange(new[] { "item_assaultsuit", "weapon_ak47",
                "weapon_flashbang", "weapon_flashbang" });
            Send(18, writer => writer.Write((byte)Cs2BuyAction.Rebuy));
            int runningMoney = startingMoney;
            string[] rebuy = { "item_assaultsuit", "weapon_ak47",
                "weapon_flashbang", "weapon_flashbang" };
            foreach (string id in rebuy)
            {
                int price;
                Check(Cs2BuyMenu.TryGetItemPrice(id, out price),
                    "rebuy item price unavailable");
                runningMoney -= price;
                yield return Expect(9);
                CheckGrant(9, id, price, runningMoney);
            }
            Check(match.GetLanPlayerState(0).Money == runningMoney,
                "host rebuy total disagreed with grants");
            Send(18, writer => writer.Write((byte)Cs2BuyAction.RefundAll));
            string[] refunds = { "weapon_flashbang", "weapon_flashbang",
                "weapon_ak47", "item_assaultsuit" };
            foreach (string id in refunds)
            {
                int price;
                Check(Cs2BuyMenu.TryGetItemPrice(id, out price),
                    "refund item price unavailable");
                runningMoney += price;
                yield return Expect(19);
                CheckGrant(19, id, price, runningMoney);
            }
            Check(runningMoney == startingMoney &&
                match.GetLanPlayerState(0).Money == startingMoney,
                "refund all did not restore host money");

            Send(18, writer => writer.Write((byte)Cs2BuyAction.Autobuy));
            foreach (string id in new[] { "item_assaultsuit", "weapon_ak47" })
            {
                int price;
                Check(Cs2BuyMenu.TryGetItemPrice(id, out price),
                    "autobuy item price unavailable");
                runningMoney -= price;
                yield return Expect(9);
                CheckGrant(9, id, price, runningMoney);
            }
            Send(18, writer => writer.Write((byte)Cs2BuyAction.RefundAll));
            foreach (string id in new[] { "weapon_ak47", "item_assaultsuit" })
            {
                int price;
                Check(Cs2BuyMenu.TryGetItemPrice(id, out price),
                    "autobuy refund price unavailable");
                runningMoney += price;
                yield return Expect(19);
                CheckGrant(19, id, price, runningMoney);
            }
            Check(runningMoney == startingMoney,
                "autobuy refund did not restore initial money");

            Send(20, writer => WriteString(writer, "weapon_ak47"));
            yield return Expect(21);
            CheckGrant(21, "weapon_ak47", akPrice,
                startingMoney - akPrice);
            yield return Expect(22);
            int donatedDropId;
            using (BinaryReader dropPacket = Reader(packet))
            {
                Check(dropPacket.ReadByte() == 22, "donation drop packet missing");
                dropPacket.ReadSingle(); dropPacket.ReadSingle();
                dropPacket.ReadSingle();
                Check(ReadString(dropPacket) == "weapon_ak47",
                    "donation drop item mismatch");
                donatedDropId = dropPacket.ReadInt32();
                Check(donatedDropId > 0 && dropPacket.ReadBoolean() &&
                    dropPacket.ReadInt32() == 1 &&
                    dropPacket.BaseStream.Position ==
                        dropPacket.BaseStream.Length,
                    "donation drop ID or donor was not serialized");
            }
            Cs2DroppedEquipment drop = Cs2DroppedEquipment.FindById(
                donatedDropId);
            Check(drop != null, "host did not create donated world item");
            Rigidbody dropBody = drop.GetComponent<Rigidbody>();
            if (dropBody != null) dropBody.isKinematic = true;
            drop.transform.position = match.GetLanPlayerState(0).Position +
                Vector3.up * 0.8f;
            yield return new WaitForSeconds(0.65f);
            Send(23, writer => writer.Write(donatedDropId));
            yield return Expect(25);
            using (BinaryReader consumed = Reader(packet))
                Check(consumed.ReadByte() == 25 &&
                    consumed.ReadInt32() == donatedDropId,
                    "pickup consumed wrong world drop");
            yield return Expect(24);
            using (BinaryReader pickup = Reader(packet))
                Check(pickup.ReadByte() == 24 &&
                    ReadString(pickup) == "weapon_ak47" &&
                    pickup.ReadInt32() == donatedDropId,
                    "pickup grant item or drop ID mismatch");
            Check(Cs2DroppedEquipment.FindById(donatedDropId) == null &&
                match.GetLanPlayerState(0).Money == startingMoney - akPrice,
                "pickup failed to consume once or charged twice");
            Send(27, writer => WriteString(writer, "weapon_ak47"));
            yield return Expect(22);
            int heldDropId;
            using (BinaryReader heldDropPacket = Reader(packet))
            {
                Check(heldDropPacket.ReadByte() == 22,
                    "held weapon drop packet missing");
                heldDropPacket.ReadSingle(); heldDropPacket.ReadSingle();
                heldDropPacket.ReadSingle();
                Check(ReadString(heldDropPacket) == "weapon_ak47",
                    "held weapon drop item mismatch");
                heldDropId = heldDropPacket.ReadInt32();
                Check(heldDropId > 0 && heldDropPacket.ReadBoolean() &&
                    heldDropPacket.ReadInt32() == 1,
                    "held weapon drop was not owner-gated");
            }
            yield return Expect(28);
            using (BinaryReader heldDropGrant = Reader(packet))
                Check(heldDropGrant.ReadByte() == 28 &&
                    ReadString(heldDropGrant) == "weapon_ak47",
                    "held weapon drop grant mismatch");
            Cs2DroppedEquipment heldDrop =
                Cs2DroppedEquipment.FindById(heldDropId);
            Check(heldDrop != null &&
                match.GetLanPlayerState(0).WeaponId != "weapon_ak47",
                "host kept the dropped rifle in the player inventory");
            Rigidbody heldDropBody = heldDrop.GetComponent<Rigidbody>();
            if (heldDropBody != null) heldDropBody.isKinematic = true;
            heldDrop.transform.position = match.GetLanPlayerState(0).Position +
                Vector3.up * 0.8f;
            yield return new WaitForSeconds(0.65f);
            Send(23, writer => writer.Write(heldDropId));
            yield return Expect(25);
            yield return Expect(24);
            using (BinaryReader repickup = Reader(packet))
                Check(repickup.ReadByte() == 24 &&
                    ReadString(repickup) == "weapon_ak47" &&
                    repickup.ReadInt32() == heldDropId,
                    "manually dropped rifle could not be picked up");
            Debug.Log("CS2 LAN buy socket probe PASS: " + assertions +
                " assertions; real TCP handshake, team gate, buy, rebuy, " +
                "autobuy, single/full refund, donation, drop and pickup grants.");
            Finish(0);
        }
        finally
        {
            if (peer != null) peer.Close();
        }
    }

    private IEnumerator Expect(byte type)
    {
        float deadline = Time.realtimeSinceStartup + PacketTimeout;
        while (Time.realtimeSinceStartup < deadline)
        {
            if (!stream.DataAvailable) { yield return null; continue; }
            byte[] next = ReadFrame();
            if (next[0] == 7 && type != 7) continue; // periodic scoreboard/pose snapshot
            Check(next[0] == type, "expected packet " + type +
                ", received " + next[0]);
            packet = next;
            yield break;
        }
        Fail("timed out waiting for packet " + type);
    }

    private static IEnumerator WaitFrames(int count)
    {
        for (int i = 0; i < count; i++) yield return null;
    }

    private void CheckGrant(byte type, string item, int amount, int money)
    {
        using (BinaryReader grant = Reader(packet))
            Check(grant.ReadByte() == type && ReadString(grant) == item &&
                grant.ReadInt32() == amount && grant.ReadInt32() == money &&
                grant.BaseStream.Position == grant.BaseStream.Length,
                "grant/refund packet disagrees with host for " + item);
    }

    private void Send(byte type, Action<BinaryWriter> body)
    {
        using (MemoryStream bytes = new MemoryStream())
        using (BinaryWriter writer = new BinaryWriter(bytes, Utf8))
        {
            writer.Write(type);
            body(writer);
            writer.Flush();
            byte[] payload = bytes.ToArray();
            byte[] frame = new byte[payload.Length + 4];
            frame[0] = (byte)(payload.Length >> 24);
            frame[1] = (byte)(payload.Length >> 16);
            frame[2] = (byte)(payload.Length >> 8);
            frame[3] = (byte)payload.Length;
            Buffer.BlockCopy(payload, 0, frame, 4, payload.Length);
            stream.Write(frame, 0, frame.Length);
        }
    }

    private byte[] ReadFrame()
    {
        byte[] header = ReadExactly(4);
        int length = header[0] << 24 | header[1] << 16 |
            header[2] << 8 | header[3];
        Check(length >= 1 && length <= Cs2LanTransport.MaxPacketBytes,
            "invalid TCP frame length");
        return ReadExactly(length);
    }

    private byte[] ReadExactly(int count)
    {
        byte[] bytes = new byte[count];
        int offset = 0;
        while (offset < count)
        {
            int read = stream.Read(bytes, offset, count - offset);
            if (read <= 0) throw new EndOfStreamException();
            offset += read;
        }
        return bytes;
    }

    private static BinaryReader Reader(byte[] bytes) =>
        new BinaryReader(new MemoryStream(bytes, false), Utf8);

    private static void WriteString(BinaryWriter writer, string value)
    {
        byte[] bytes = Utf8.GetBytes(value);
        writer.Write((ushort)bytes.Length);
        writer.Write(bytes);
    }

    private static string ReadString(BinaryReader reader)
    {
        int count = reader.ReadUInt16();
        return Utf8.GetString(reader.ReadBytes(count));
    }

    private static object PlayerRecord(Cs2LocalMatch match)
    {
        FieldInfo field = typeof(Cs2LocalMatch).GetField("lanPlayers",
            BindingFlags.Instance | BindingFlags.NonPublic);
        return ((IList)field.GetValue(match))[0];
    }

    private static object Field(object target, string name) =>
        target.GetType().GetField(name).GetValue(target);

    private static int FreePort()
    {
        TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private void Check(bool condition, string message)
    {
        assertions++;
        if (!condition)
        {
            Fail(message);
            throw new InvalidOperationException(message);
        }
    }

    private static void Fail(string message)
    {
        Debug.LogError("CS2 LAN buy socket probe FAIL: " + message);
        Finish(1);
    }

    private static void Finish(int exitCode)
    {
        SessionState.SetBool(ArmKey, false);
        EditorApplication.update -= Watchdog;
        if (Application.isBatchMode) EditorApplication.Exit(exitCode);
    }
}
#endif
