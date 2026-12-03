using System;
using System.Collections.Generic;
using UnityEngine;

public struct Cs2RecoilStance
{
    public bool Crouched;
    public bool Airborne;
    public float SpeedUnits;
}

/// <summary>
/// Source 2 uniform random stream. Same Park-Miller shuffle the recoil
/// pattern uses to turn m_nRecoilSeed into a kick per shot.
/// </summary>
public sealed class Cs2UniformRandom
{
    private const int Multiplier = 16807;
    private const int Modulus = int.MaxValue;
    private const int Quotient = 127773;
    private const int Remainder = 2836;
    private const int TableSize = 32;
    private const int TableDivisor = 1 + (Modulus - 1) / TableSize;
    private const float Scale = 1f / Modulus;
    private const float MaxFraction = 1f - 1.2e-7f;

    private int state;
    private int previous;
    private readonly int[] table = new int[TableSize];

    public void SetSeed(int seed)
    {
        if (seed == int.MinValue) seed = int.MaxValue;
        state = seed < 0 ? seed : -seed;
        previous = 0;
    }

    public float RandomFloat(float low, float high)
    {
        float fraction = Mathf.Min(Scale * Next(), MaxFraction);
        return fraction * (high - low) + low;
    }

    private int Next()
    {
        if (state <= 0 || previous == 0)
        {
            state = -state < 1 ? 1 : -state;
            for (int i = TableSize + 7; i >= 0; i--)
            {
                Advance();
                if (i < TableSize) table[i] = state;
            }
            previous = table[0];
        }

        Advance();
        int slot = previous / TableDivisor;
        previous = table[slot];
        table[slot] = state;
        return previous;
    }

    private void Advance()
    {
        int k = state / Quotient;
        state = Multiplier * (state - k * Quotient) - Remainder * k;
        if (state < 0) state += Modulus;
    }
}

public struct Cs2RecoilKick
{
    public float Angle;
    public float Magnitude;
}

public sealed class Cs2RecoilPattern
{
    public const int Length = 64;
    private const float FullAutoSmoothing = 0.55f;
    private const int SuppressionShots = 4;
    private const float SuppressionFactor = 0.75f;

    private readonly Cs2RecoilKick[] table = new Cs2RecoilKick[2 * Length];

    public Cs2RecoilKick Sample(int mode, int shot)
    {
        return table[mode * Length + (shot & (Length - 1))];
    }

    public static bool AkKickMatches(out string detail)
    {
        Cs2RecoilWeapon weapon;
        if (!Cs2WeaponRecoilTable.TryGet("weapon_ak47", out weapon) ||
            weapon.RecoilSeed != 223 || weapon.AngleVariance(0) != 70f ||
            weapon.Magnitude(0) != 30f || weapon.Cycle(0) != 0.1f || !weapon.FullAuto)
        {
            detail = "AK-47 recoil fields are not the official set";
            return false;
        }

        Cs2RecoilPattern pattern = new Cs2RecoilPattern(weapon);
        Cs2RecoilKick first = pattern.Sample(0, 0);
        Cs2RecoilKick second = pattern.Sample(0, 1);
        bool match = Mathf.Abs(first.Angle - 27.330322f) < 0.001f &&
            Mathf.Abs(first.Magnitude - 22.5f) < 0.001f &&
            Mathf.Abs(second.Angle - (-17.830391f)) < 0.001f &&
            Mathf.Abs(second.Magnitude - 21.632812f) < 0.001f;
        detail = match ? null :
            "AK pattern " + first.Angle.ToString("0.000") + " / " + first.Magnitude.ToString("0.000") +
            " then " + second.Angle.ToString("0.000") + " / " + second.Magnitude.ToString("0.000");
        return match;
    }

    public static bool Mag7PelletsSeparate(out string detail)
    {
        Cs2RecoilWeapon weapon;
        if (!Cs2WeaponRecoilTable.TryGet("weapon_mag7", out weapon) ||
            weapon.Bullets != 8 || weapon.SpreadSeed != 19899236 || weapon.Spread(0) != 0.04f)
        {
            detail = "MAG-7 pellet fields are not the official set";
            return false;
        }

        Cs2SprayBook book = new Cs2SprayBook();
        Vector3[] directions = new Vector3[8];
        int count = book.Fill(1, weapon, 0f, default(Cs2RecoilStance), Vector3.forward, Vector3.up, directions);
        float widest = 0f;
        for (int i = 1; i < count; i++)
            widest = Mathf.Max(widest, Vector3.Angle(directions[0], directions[i]));
        detail = "MAG-7 pellet spread " + widest.ToString("0.00") + " deg";
        return count == 8 && widest > 0.5f;
    }

    public static bool ScopedRecoilMatches(out string detail)
    {
        Cs2RecoilWeapon awp;
        if (!Cs2WeaponRecoilTable.TryGet("weapon_awp", out awp) || awp.Scoped || awp.Mode != 0 ||
            awp.Magnitude(0) != 78f || awp.Magnitude(1) != 25f ||
            awp.MagnitudeVariance(0) != 15f || awp.MagnitudeVariance(1) != 2f)
        {
            detail = "AWP scoped recoil pair is not the official set";
            return false;
        }

        awp.Scoped = true;
        if (awp.Mode != 1 || awp.Magnitude(awp.Mode) != 25f)
        {
            detail = "AWP scope did not select recoil mode 1";
            return false;
        }

        Cs2RecoilWeapon sg;
        if (!Cs2WeaponRecoilTable.TryGet("weapon_sg556", out sg) || sg.Mode != 0 ||
            sg.Magnitude(0) != 28f || sg.Magnitude(1) != 19f)
        {
            detail = "SG 553 scoped recoil pair is not the official set";
            return false;
        }
        sg.Scoped = true;
        if (sg.Mode != 1 || sg.Magnitude(sg.Mode) != 19f)
        {
            detail = "SG 553 scope did not select recoil mode 1";
            return false;
        }

        Cs2RecoilWeapon aug;
        if (!Cs2WeaponRecoilTable.TryGet("weapon_aug", out aug) || aug.Magnitude(0) != 24f ||
            aug.Magnitude(1) != 16f)
        {
            detail = "AUG scoped recoil pair is not the official set";
            return false;
        }
        aug.Scoped = true;
        if (aug.Mode != 1) 
        {
            detail = "AUG scope did not select recoil mode 1";
            return false;
        }

        Cs2RecoilWeapon silenced;
        Cs2RecoilWeapon rifle;
        if (!Cs2WeaponRecoilTable.TryGet("weapon_m4a1_silencer", out silenced) ||
            !silenced.Silenced || silenced.Scoped || silenced.Mode != 1 ||
            !Cs2WeaponRecoilTable.TryGet("weapon_usp_silencer", out silenced) ||
            silenced.Mode != 1 ||
            !Cs2WeaponRecoilTable.TryGet("weapon_ak47", out rifle) || rifle.Mode != 0)
        {
            detail = "silencer or unscoped rifle recoil mode changed";
            return false;
        }

        Cs2SprayBook book = new Cs2SprayBook();
        Vector3[] directions = new Vector3[1];
        Cs2RecoilWeapon hipFire;
        Cs2WeaponRecoilTable.TryGet("weapon_awp", out hipFire);
        book.Fill(1, hipFire, 0f, default(Cs2RecoilStance), Vector3.forward, Vector3.up, directions);
        Vector2 cameraDegrees;
        Vector2 ignored;
        book.ReadOffsets(1, out cameraDegrees, out ignored);
        float unscopedKick = cameraDegrees.magnitude;
        book.Clear();
        book.Fill(1, awp, 0f, default(Cs2RecoilStance), Vector3.forward, Vector3.up, directions);
        book.ReadOffsets(1, out cameraDegrees, out ignored);
        if (cameraDegrees.magnitude <= 0f || cameraDegrees.magnitude >= unscopedKick * 0.5f)
        {
            detail = "AWP scoped kick " + cameraDegrees.magnitude.ToString("0.000") +
                " is not below half of unscoped " + unscopedKick.ToString("0.000");
            return false;
        }

        detail = null;
        return true;
    }

    public Cs2RecoilPattern(Cs2RecoilWeapon weapon)
    {
        Cs2UniformRandom random = new Cs2UniformRandom();
        for (int mode = 0; mode < 2; mode++)
        {
            random.SetSeed(weapon.RecoilSeed);
            float shotAngle = 0f;
            float shotMagnitude = 0f;
            for (int shot = 0; shot < Length; shot++)
            {
                float newAngle = weapon.Angle(mode) +
                    random.RandomFloat(-weapon.AngleVariance(mode), weapon.AngleVariance(mode));
                float newMagnitude = weapon.Magnitude(mode) +
                    random.RandomFloat(-weapon.MagnitudeVariance(mode), weapon.MagnitudeVariance(mode));
                if (weapon.FullAuto && shot > 0)
                {
                    shotAngle += (newAngle - shotAngle) * FullAutoSmoothing;
                    shotMagnitude += (newMagnitude - shotMagnitude) * FullAutoSmoothing;
                }
                else
                {
                    shotAngle = newAngle;
                    shotMagnitude = newMagnitude;
                }

                if (weapon.FullAuto && shot < SuppressionShots)
                    shotMagnitude *= Mathf.Lerp(SuppressionFactor, 1f, shot / (float)SuppressionShots);
                table[mode * Length + shot] = new Cs2RecoilKick
                {
                    Angle = shotAngle,
                    Magnitude = shotMagnitude
                };
            }
        }
    }
}

/// <summary>
/// Per-shooter spray. Bullets use the aim punch. The camera adds the
/// smaller view punch and a scaled copy of the same aim punch.
/// </summary>
public struct Cs2ShotAccuracySnapshot
{
    public Vector2 AimPunchDegrees;
    public float RecoilIndex;
    public float FirePenalty;
    public float Inaccuracy;
    public float Spread;
}

public sealed class Cs2SprayBook
{
    private const float Tick = 1f / 64f;
    private const float VelocityDecay = 4.5f;
    private const float ExponentialDecay = 8f;
    private const float LinearDecay = 18f;
    private const float ViewPunchDecay = 18f;
    public const float BulletScale = 2f;
    public const float ViewScale = BulletScale * 0.45f;
    public const float ViewmodelScale = ViewScale + BulletScale * 0.325f;
    public const float ViewPunchScale = 0.055f;

    private readonly Dictionary<int, Spray> sprays = new Dictionary<int, Spray>();
    private readonly Dictionary<string, Cs2RecoilPattern> patterns =
        new Dictionary<string, Cs2RecoilPattern>();

    public void Clear()
    {
        sprays.Clear();
    }

    public int Fill(int ownerId, Cs2RecoilWeapon weapon, float now, Cs2RecoilStance stance,
        Vector3 forward, Vector3 up, Vector3[] directions)
    {
        int ignoredSeed;
        return Fill(ownerId, weapon, now, stance, forward, up, directions,
            out ignoredSeed);
    }

    public int Fill(int ownerId, Cs2RecoilWeapon weapon, float now, Cs2RecoilStance stance,
        Vector3 forward, Vector3 up, Vector3[] directions, out int shotSeed)
    {
        Cs2ShotAccuracySnapshot ignored;
        return Fill(ownerId, weapon, now, stance, forward, up, directions,
            out shotSeed, out ignored);
    }

    public int Fill(int ownerId, Cs2RecoilWeapon weapon, float now, Cs2RecoilStance stance,
        Vector3 forward, Vector3 up, Vector3[] directions, out int shotSeed,
        out Cs2ShotAccuracySnapshot snapshot)
    {
        shotSeed = 0;
        snapshot = default(Cs2ShotAccuracySnapshot);
        if (directions == null || directions.Length == 0 || forward.sqrMagnitude < 0.0001f)
            return 0;
        Spray spray = SprayFor(ownerId);
        if (spray.WeaponId != weapon.Id)
            Reset(spray, weapon.Id, now);
        else
            CatchUp(spray, weapon, now, stance);

        int mode = weapon.Mode;
        Cs2RecoilPattern pattern = Pattern(weapon);
        Vector3 punched = ApplyAimPunch(forward, up, spray.Punch.x * BulletScale, spray.Punch.y * BulletScale);
        float inaccuracy = Inaccuracy(weapon, mode, stance, spray.FirePenalty);
        float spread = weapon.Spread(mode);
        snapshot = new Cs2ShotAccuracySnapshot
        {
            AimPunchDegrees = spray.Punch * BulletScale,
            RecoilIndex = spray.RecoilIndex,
            FirePenalty = spray.FirePenalty,
            Inaccuracy = inaccuracy,
            Spread = spread
        };
        int baseSeed = weapon.SpreadSeed != 0 ? weapon.SpreadSeed : weapon.RecoilSeed;
        // CS2 shotguns use a weapon-specific pellet pattern. Keep their
        // spread stream fixed across shots while recoil and stance still
        // affect the direction and size of that pattern.
        shotSeed = weapon.SpreadSeed != 0 && weapon.Bullets > 1
            ? baseSeed : unchecked(baseSeed + spray.Serial * 1664525 + 1);
        spray.Random.SetSeed(shotSeed);

        int bullets = weapon.Bullets < 1 ? 1 : weapon.Bullets;
        if (bullets > directions.Length) bullets = directions.Length;
        for (int i = 0; i < bullets; i++)
            directions[i] = Cone(punched, up, inaccuracy, spread, spray.Random);

        Cs2RecoilKick kickSample = pattern.Sample(mode, (int)spray.RecoilIndex);
        float radians = kickSample.Angle * Mathf.Deg2Rad;
        Vector2 kick = new Vector2(Mathf.Cos(radians), Mathf.Sin(radians)) * kickSample.Magnitude;
        spray.Velocity -= kick;
        spray.FirePenalty += weapon.Fire(mode);
        spray.RecoilIndex += 1f;
        spray.LastShotTime = spray.Clock;
        spray.ViewPunch += -kick * ViewPunchScale;
        spray.Serial++;
        return bullets;
    }

    public void Advance(int ownerId, float now, Cs2RecoilStance stance, string scopedWeaponId)
    {
        Spray spray;
        Cs2RecoilWeapon weapon;
        if (!sprays.TryGetValue(ownerId, out spray) || !spray.Started) return;
        if (!Cs2WeaponRecoilTable.TryGet(spray.WeaponId, out weapon)) return;
        weapon.Scoped = !string.IsNullOrEmpty(scopedWeaponId) &&
            string.Equals(weapon.Id, scopedWeaponId, StringComparison.OrdinalIgnoreCase);
        CatchUp(spray, weapon, now, stance);
    }

    public void ReadOffsets(int ownerId, out Vector2 cameraDegrees, out Vector2 viewmodelExtraDegrees)
    {
        cameraDegrees = Vector2.zero;
        viewmodelExtraDegrees = Vector2.zero;
        Spray spray;
        if (!sprays.TryGetValue(ownerId, out spray)) return;
        cameraDegrees = spray.ViewPunch + spray.Punch * ViewScale;
        viewmodelExtraDegrees = spray.Punch * (ViewmodelScale - ViewScale);
    }

    public float ReadFirePenalty(int ownerId)
    {
        Spray spray;
        return sprays.TryGetValue(ownerId, out spray) ? spray.FirePenalty : 0f;
    }

    /// <summary>
    /// Current, non-random accuracy using the exact stance, recovery and weapon
    /// formula sampled by Fill before each shot. Advance the spray first. A
    /// weapon change starts with its own base accuracy; stale spray is ignored.
    /// </summary>
    public Cs2ShotAccuracySnapshot ReadLiveSnapshot(int ownerId,
        Cs2RecoilWeapon weapon, Cs2RecoilStance stance)
    {
        Spray spray = null;
        bool current = sprays.TryGetValue(ownerId, out spray) && spray.Started &&
            string.Equals(spray.WeaponId, weapon.Id, StringComparison.OrdinalIgnoreCase);
        float firePenalty = current ? spray.FirePenalty : 0f;
        return new Cs2ShotAccuracySnapshot
        {
            AimPunchDegrees = current ? spray.Punch * BulletScale : Vector2.zero,
            RecoilIndex = current ? spray.RecoilIndex : 0f,
            FirePenalty = firePenalty,
            Inaccuracy = Inaccuracy(weapon, weapon.Mode, stance, firePenalty),
            Spread = weapon.Spread(weapon.Mode)
        };
    }

    private Spray SprayFor(int ownerId)
    {
        Spray spray;
        if (!sprays.TryGetValue(ownerId, out spray))
        {
            spray = new Spray();
            sprays.Add(ownerId, spray);
        }
        return spray;
    }

    private static void Reset(Spray spray, string weaponId, float now)
    {
        spray.WeaponId = weaponId;
        spray.RecoilIndex = 0f;
        spray.FirePenalty = 0f;
        spray.Punch = Vector2.zero;
        spray.ViewPunch = Vector2.zero;
        spray.Velocity = Vector2.zero;
        spray.Serial = 0;
        spray.Started = true;
        spray.Clock = now;
        spray.LastShotTime = now;
    }

    private static void CatchUp(Spray spray, Cs2RecoilWeapon weapon, float now, Cs2RecoilStance stance)
    {
        if (!spray.Started)
        {
            Reset(spray, weapon.Id, now);
            return;
        }

        float left = now - spray.Clock;
        if (left < 0f) left = 0f;
        int mode = weapon.Mode;
        float cycle = weapon.Cycle(mode);
        while (left > 0.0000001f)
        {
            float step = left > Tick ? Tick : left;
            left -= step;
            spray.Clock += step;
            Integrate(spray, step);
            if (spray.RecoilIndex > 0f && spray.Clock > spray.LastShotTime + cycle + Tick)
            {
                spray.RecoilIndex *= Mathf.Pow(0.01f, step);
                if (spray.RecoilIndex <= 0.1f) spray.RecoilIndex = 0f;
            }

            float recovery = Recovery(weapon, stance.Crouched, spray.RecoilIndex);
            if (spray.FirePenalty > 0f && recovery > 0f)
                spray.FirePenalty *= Mathf.Exp(-step / recovery);
        }
    }

    private static void Integrate(Spray spray, float step)
    {
        spray.ViewPunch *= Mathf.Exp(-ViewPunchDecay * step);
        spray.Velocity *= Mathf.Exp(-VelocityDecay * step);
        Vector2 punch = spray.Punch * Mathf.Exp(-ExponentialDecay * step);
        float length = punch.magnitude;
        float linear = LinearDecay * step;
        punch = length > linear ? punch * (1f - linear / length) : Vector2.zero;
        spray.Punch = punch + spray.Velocity * step;
    }

    private static float Recovery(Cs2RecoilWeapon weapon, bool crouched, float index)
    {
        float start = crouched ? weapon.RecoveryCrouch : weapon.RecoveryStand;
        float end = crouched ? weapon.RecoveryCrouchFinal : weapon.RecoveryStandFinal;
        if (end < 0f) end = start;
        if (weapon.RecoveryEnd <= weapon.RecoveryStart)
            return index >= weapon.RecoveryEnd ? end : start;
        float blend = Mathf.Clamp01((index - weapon.RecoveryStart) /
            (weapon.RecoveryEnd - weapon.RecoveryStart));
        return Mathf.Lerp(start, end, blend);
    }

    private static float Inaccuracy(Cs2RecoilWeapon weapon, int mode, Cs2RecoilStance stance,
        float firePenalty)
    {
        float stanceCone = stance.Airborne
            ? weapon.Stand(mode) + weapon.Jump(mode)
            : stance.Crouched ? weapon.Crouch(mode) : weapon.Stand(mode);
        float move = 0f;
        float maxSpeed = weapon.MaxSpeed(mode);
        if (maxSpeed > 1f)
        {
            float low = maxSpeed * 0.34f;
            float high = maxSpeed * 0.95f;
            float scale = high > low ? (stance.SpeedUnits - low) / (high - low) : 0f;
            move = Mathf.Clamp01(scale) * weapon.Move(mode);
        }
        return stanceCone + move + firePenalty;
    }

    private Cs2RecoilPattern Pattern(Cs2RecoilWeapon weapon)
    {
        Cs2RecoilPattern pattern;
        if (!patterns.TryGetValue(weapon.Id, out pattern))
        {
            pattern = new Cs2RecoilPattern(weapon);
            patterns.Add(weapon.Id, pattern);
        }
        return pattern;
    }

    // Shared with the crosshair presenter so follow recoil projects the same
    // pre-spread shot direction that Fill uses, relative to the punched camera.
    public static Vector3 ApplyAimPunch(Vector3 forward, Vector3 up,
        float pitchDegrees, float yawDegrees)
    {
        Vector3 right = SpreadRight(forward, up);
        Quaternion yaw = Quaternion.AngleAxis(yawDegrees, Vector3.up);
        Vector3 turned = yaw * forward.normalized;
        Vector3 turnedRight = yaw * right;
        return (Quaternion.AngleAxis(pitchDegrees, turnedRight) * turned).normalized;
    }

    private static Vector3 Cone(Vector3 forward, Vector3 up, float inaccuracy, float spread,
        Cs2UniformRandom random)
    {
        float theta0 = random.RandomFloat(0f, Mathf.PI * 2f);
        float radius0 = random.RandomFloat(0f, 1f);
        float theta1 = random.RandomFloat(0f, Mathf.PI * 2f);
        float radius1 = random.RandomFloat(0f, 1f);
        float x = radius0 * Mathf.Cos(theta0) * inaccuracy + radius1 * Mathf.Cos(theta1) * spread;
        float y = radius0 * Mathf.Sin(theta0) * inaccuracy + radius1 * Mathf.Sin(theta1) * spread;
        Vector3 right = SpreadRight(forward, up);
        Vector3 coneUp = Vector3.Cross(forward, right).normalized;
        return (forward + right * x + coneUp * y).normalized;
    }

    private static Vector3 SpreadRight(Vector3 forward, Vector3 up)
    {
        Vector3 right = Vector3.Cross(up, forward);
        if (right.sqrMagnitude < 0.0001f)
            right = Vector3.Cross(Vector3.up, forward);
        if (right.sqrMagnitude < 0.0001f)
            right = Vector3.Cross(Vector3.right, forward);
        return right.normalized;
    }

    private sealed class Spray
    {
        public string WeaponId;
        public float RecoilIndex;
        public float LastShotTime;
        public float Clock;
        public bool Started;
        public float FirePenalty;
        public Vector2 Punch;
        public Vector2 ViewPunch;
        public Vector2 Velocity;
        public int Serial;
        public readonly Cs2UniformRandom Random = new Cs2UniformRandom();
    }
}
