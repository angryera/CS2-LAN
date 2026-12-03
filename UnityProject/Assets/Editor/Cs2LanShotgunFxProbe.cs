using System;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>Map-free checks for bounded LAN shotgun pellet effects.</summary>
public static class Cs2LanShotgunFxProbe
{
    private const BindingFlags InstanceFields = BindingFlags.Instance |
        BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags PrivateInstance = BindingFlags.Instance |
        BindingFlags.NonPublic;
    private static int assertions;
    private static Type pelletType;
    private static MethodInfo buildPellets;
    private static MethodInfo readPacket;
    private static object shotFxType;

    [MenuItem("Tools/CS2 Viewer/Verify LAN Shotgun FX")]
    public static void RunBatch()
    {
        assertions = 0;
        GameObject fixture = new GameObject("LAN shotgun FX probe");
        fixture.SetActive(false);
        try
        {
            Cs2LanSession session = fixture.AddComponent<Cs2LanSession>();
            pelletType = typeof(Cs2LanSession).GetNestedType("CosmeticPellet",
                BindingFlags.NonPublic);
            Type packetType = typeof(Cs2LanSession).GetNestedType("PacketType",
                BindingFlags.NonPublic);
            buildPellets = typeof(Cs2LanSession).GetMethod("BuildCosmeticPellets",
                PrivateInstance);
            readPacket = typeof(Cs2LanSession).GetMethod("ReadClientPacket",
                PrivateInstance);
            Require(pelletType != null && packetType != null && buildPellets != null &&
                readPacket != null, "shotgun FX codec hooks missing");
            shotFxType = Enum.ToObject(packetType, 8);

            string[] shotguns = { "weapon_sawedoff", "weapon_mag7",
                "weapon_nova", "weapon_xm1014" };
            foreach (string weaponId in shotguns)
                CheckWeapon(session, weaponId);
            CheckImpactsAndDecoder(session, fixture.transform);
            Debug.Log("CS2 Viewer: LAN shotgun FX probe passed: " + assertions +
                " assertions; all shotgun pellet counts, distinct seeded paths, " +
                "impact metadata, bounded packet, and malformed packet rejection.");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            else throw;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(fixture);
        }
    }

    private static void CheckWeapon(Cs2LanSession session, string weaponId)
    {
        Vector3[] original = new Vector3[16];
        Cs2RecoilWeapon recoil;
        Require(Cs2WeaponRecoilTable.TryGet(weaponId, out recoil),
            weaponId + " has no recoil record");
        int seed;
        Cs2ShotAccuracySnapshot accuracy;
        int count = new Cs2SprayBook().Fill(77, recoil, 0f,
            default(Cs2RecoilStance), Vector3.forward, Vector3.up,
            original, out seed, out accuracy);
        Cs2WeaponDamage.Profile profile = Cs2WeaponDamage.Get(weaponId, false);
        Require(count == profile.Pellets && count >= 6 && count <= 9,
            weaponId + " has an unexpected pellet count");
        Cs2ShotReport shot = new Cs2ShotReport
        {
            ShotId = 41,
            WeaponId = weaponId,
            Origin = Vector3.zero,
            AimDirection = Vector3.forward,
            FirstPelletDirection = original[0],
            FirstPelletEnd = original[0] * profile.RangeMeters,
            SpreadSeed = seed,
            Accuracy = accuracy,
            PlannedPelletCount = count
        };
        Array pellets = (Array)buildPellets.Invoke(session, new object[] { shot });
        Require(pellets.Length == count, weaponId + " FX lost pellets");
        for (int i = 0; i < count; i++)
        {
            Vector3 end = ReadVectorField(pellets.GetValue(i), "End");
            Require(Vector3.Angle(end.normalized, original[i]) < 0.02f,
                weaponId + " pellet " + i + " diverged from the host spread");
            Require(Mathf.Abs(end.magnitude - profile.RangeMeters) < 0.01f,
                weaponId + " miss range changed");
            if (i > 0)
                Require((end - ReadVectorField(pellets.GetValue(0), "End"))
                    .sqrMagnitude > 0.000001f,
                    weaponId + " pellet collapsed onto the first ray");
        }
    }

    private static void CheckImpactsAndDecoder(Cs2LanSession session,
        Transform fixture)
    {
        Cs2RecoilWeapon recoil;
        Require(Cs2WeaponRecoilTable.TryGet("weapon_mag7", out recoil),
            "MAG-7 recoil missing");
        Vector3[] directions = new Vector3[16];
        int seed;
        Cs2ShotAccuracySnapshot accuracy;
        int count = new Cs2SprayBook().Fill(12, recoil, 0f,
            default(Cs2RecoilStance), Vector3.forward, Vector3.up,
            directions, out seed, out accuracy);
        GameObject target = new GameObject("impact target");
        target.transform.SetParent(fixture, false);
        Cs2Damageable victim = target.AddComponent<Cs2Damageable>();
        Cs2ShotImpactReport[] impacts = (Cs2ShotImpactReport[])
            typeof(Cs2LanSession).GetField("pendingPelletImpacts",
                PrivateInstance).GetValue(session);
        bool[] hasImpact = (bool[])typeof(Cs2LanSession)
            .GetField("pendingPelletHasImpact", PrivateInstance).GetValue(session);
        typeof(Cs2LanSession).GetField("pendingImpactShotId", PrivateInstance)
            .SetValue(session, 42);
        hasImpact[2] = true;
        impacts[2] = new Cs2ShotImpactReport
        {
            ShotId = 42,
            PelletIndex = 2,
            Point = new Vector3(0.2f, 0.1f, 2f),
            Normal = -Vector3.forward,
            IncomingDirection = Vector3.forward,
            Victim = victim
        };
        Cs2ShotReport shot = new Cs2ShotReport
        {
            ShotId = 42,
            WeaponId = "weapon_mag7",
            Origin = Vector3.zero,
            AimDirection = Vector3.forward,
            FirstPelletDirection = directions[0],
            FirstPelletEnd = directions[0] * 25f,
            SpreadSeed = seed,
            Accuracy = accuracy,
            PlannedPelletCount = count
        };
        Array pellets = (Array)buildPellets.Invoke(session, new object[] { shot });
        Require(pellets.Length == 8, "MAG-7 FX payload omitted pellets");
        Require(ReadVectorField(pellets.GetValue(2), "End") == impacts[2].Point &&
            ReadVectorField(pellets.GetValue(2), "Normal") == -Vector3.forward &&
            ReadVectorField(pellets.GetValue(2), "Incoming") == Vector3.forward &&
            ReadByteField(pellets.GetValue(2), "Flags") == 3,
            "confirmed pellet impact metadata was lost");
        byte[] valid = WriteShotFx(pellets, "weapon_mag7", -1, false, false, false);
        Require(valid.Length < Cs2LanTransport.MaxPacketBytes,
            "shotgun FX exceeds transport packet cap");
        Decode(session, valid, true);
        Decode(session, WriteShotFx(pellets, "weapon_mag7", 7, false,
            false, false), false);
        Decode(session, WriteShotFx(pellets, "weapon_mag7", -1, true,
            false, false), false);
        Decode(session, WriteShotFx(pellets, "weapon_mag7", -1, false,
            true, false), false);
        Decode(session, WriteShotFx(pellets, "weapon_mag7", -1, false,
            false, true), false);
        byte[] truncated = new byte[valid.Length - 1];
        Array.Copy(valid, truncated, truncated.Length);
        Decode(session, truncated, false);
        Array empty = Array.CreateInstance(pelletType, 0);
        Decode(session, WriteShotFx(empty, "weapon_ak47", -1, false,
            false, false), true);
        Decode(session, WriteShotFx(empty, "weapon_mag7", -1, false,
            false, false), false);
    }

    private static byte[] WriteShotFx(Array pellets, string weaponId,
        int countOverride, bool badEnd, bool badFlags, bool trailing)
    {
        using (MemoryStream stream = new MemoryStream())
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8))
        {
            writer.Write(0);
            WriteVector(writer, Vector3.zero);
            WriteVector(writer, Vector3.forward * 5f);
            byte[] name = Encoding.UTF8.GetBytes(weaponId);
            writer.Write((ushort)name.Length);
            writer.Write(name);
            writer.Write((uint)1);
            writer.Write((byte)Cs2WorldAction.Fire);
            WriteVector(writer, Vector3.forward);
            writer.Write((byte)(countOverride >= 0 ? countOverride : pellets.Length));
            for (int i = 0; i < pellets.Length; i++)
            {
                object pellet = pellets.GetValue(i);
                WriteVector(writer, badEnd && i == 1 ? Vector3.forward * 100f :
                    ReadVectorField(pellet, "End"));
                WriteVector(writer, ReadVectorField(pellet, "Normal"));
                WriteVector(writer, ReadVectorField(pellet, "Incoming"));
                writer.Write(badFlags && i == 2 ? (byte)4 :
                    ReadByteField(pellet, "Flags"));
            }
            if (trailing) writer.Write((byte)0xFF);
            writer.Flush();
            return stream.ToArray();
        }
    }

    private static void Decode(Cs2LanSession session, byte[] bytes,
        bool expectedValid)
    {
        bool valid = true;
        using (MemoryStream stream = new MemoryStream(bytes))
        using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
            try { readPacket.Invoke(session, new object[] { shotFxType, reader }); }
            catch (TargetInvocationException error)
            {
                if (!(error.InnerException is InvalidDataException) &&
                    !(error.InnerException is EndOfStreamException))
                    throw;
                valid = false;
            }
        Require(valid == expectedValid,
            "shotgun FX decoder " + (expectedValid ? "rejected valid" :
                "accepted malformed") + " packet");
    }

    private static Vector3 ReadVectorField(object pellet, string name) =>
        (Vector3)pelletType.GetField(name, InstanceFields).GetValue(pellet);

    private static byte ReadByteField(object pellet, string name) =>
        (byte)pelletType.GetField(name, InstanceFields).GetValue(pellet);

    private static void WriteVector(BinaryWriter writer, Vector3 value)
    {
        writer.Write(value.x);
        writer.Write(value.y);
        writer.Write(value.z);
    }

    private static void Require(bool condition, string message)
    {
        assertions++;
        if (!condition) throw new InvalidOperationException(message);
    }
}
