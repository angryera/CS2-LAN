// Generated from the decompiled CS2 weapon script
// D:\Work\CS2\.local\weapons-vdata\scripts\weapons.vdata
// by D:\Work\CS2\.local\weapons-vdata\generate-recoil-table.py.
// Do not edit by hand. Regenerate from scripts/weapons.vdata_c.

using System;
using System.Collections.Generic;

public struct Cs2RecoilWeapon
{
    public string Id;
    public bool FullAuto;
    public bool Silenced;
    public int Bullets;
    public int SpreadSeed;
    public int RecoilSeed;
    public float Cycle0, Cycle1;
    public float MaxSpeed0, MaxSpeed1;
    public float Spread0, Spread1;
    public float Crouch0, Crouch1;
    public float Stand0, Stand1;
    public float Jump0, Jump1;
    public float Move0, Move1;
    public float Fire0, Fire1;
    public float Angle0, Angle1;
    public float AngleVariance0, AngleVariance1;
    public float Magnitude0, Magnitude1;
    public float MagnitudeVariance0, MagnitudeVariance1;
    public float RecoveryCrouch, RecoveryStand;
    public float RecoveryCrouchFinal, RecoveryStandFinal;
    public int RecoveryStart, RecoveryEnd;

    // Set while the player is scoped. Silencers stay on mode 1 either way.
    public bool Scoped;

    public float Cycle(int mode) { return mode == 0 ? Cycle0 : Cycle1; }
    public float MaxSpeed(int mode) { return mode == 0 ? MaxSpeed0 : MaxSpeed1; }
    public float Spread(int mode) { return mode == 0 ? Spread0 : Spread1; }
    public float Crouch(int mode) { return mode == 0 ? Crouch0 : Crouch1; }
    public float Stand(int mode) { return mode == 0 ? Stand0 : Stand1; }
    public float Jump(int mode) { return mode == 0 ? Jump0 : Jump1; }
    public float Move(int mode) { return mode == 0 ? Move0 : Move1; }
    public float Fire(int mode) { return mode == 0 ? Fire0 : Fire1; }
    public float Angle(int mode) { return mode == 0 ? Angle0 : Angle1; }
    public float AngleVariance(int mode) { return mode == 0 ? AngleVariance0 : AngleVariance1; }
    public float Magnitude(int mode) { return mode == 0 ? Magnitude0 : Magnitude1; }
    public float MagnitudeVariance(int mode) { return mode == 0 ? MagnitudeVariance0 : MagnitudeVariance1; }

    public int Mode { get { return Silenced || Scoped ? 1 : 0; } }
}

public static class Cs2WeaponRecoilTable
{
    private static readonly Dictionary<string, Cs2RecoilWeapon> Weapons = Build();

    public static bool TryGet(string weaponId, out Cs2RecoilWeapon weapon)
    {
        return Weapons.TryGetValue(weaponId ?? string.Empty, out weapon);
    }

    public static int Count { get { return Weapons.Count; } }

    private static Dictionary<string, Cs2RecoilWeapon> Build()
    {
        Dictionary<string, Cs2RecoilWeapon> weapons =
            new Dictionary<string, Cs2RecoilWeapon>(StringComparer.OrdinalIgnoreCase);
        Add(weapons, "weapon_g3sg1", true, false, 1, 0, 29908, 0.25f, 0.25f, 215.0f, 120.0f, 0.0003f, 0.0003f, 0.01935f, 0.0015f, 0.0258f, 0.002f, 0.15377f, 0.15377f, 0.15048f, 0.15048f, 0.01861f, 0.01861f, 0.0f, 0.0f, 30.0f, 30.0f, 30.0f, 30.0f, 4.0f, 4.0f, 0.388808f, 0.544331f, 0.388808f, 0.544331f, 2, 5);
        Add(weapons, "weapon_galilar", true, false, 1, 0, 51191, 0.09f, 0.09f, 215.0f, 215.0f, 0.0006f, 0.0006f, 0.00658f, 0.00484f, 0.00877f, 0.00778f, 0.14978f, 0.14978f, 0.12356f, 0.10652f, 0.007f, 0.00585f, 0.0f, 0.0f, 70.0f, 70.0f, 21.0f, 21.0f, 1.0f, 1.0f, 0.15f, 0.3f, 0.47f, 0.5f, 2, 5);
        Add(weapons, "weapon_m249", true, false, 1, 0, 50310, 0.08f, 0.08f, 195.0f, 195.0f, 0.002f, 0.002f, 0.00534f, 0.00534f, 0.0077f, 0.0077f, 0.27947f, 0.27947f, 0.15625f, 0.15625f, 0.00356f, 0.00356f, 0.0f, 0.0f, 50.0f, 50.0f, 25.0f, 25.0f, 2.0f, 2.0f, 0.592093f, 0.828931f, 0.592093f, 0.828931f, 2, 5);
        Add(weapons, "weapon_famas", true, false, 1, 0, 39623, 0.09f, 0.09f, 220.0f, 220.0f, 0.0006f, 0.0006f, 0.0055f, 0.00325f, 0.00759f, 0.00369f, 0.11039f, 0.11039f, 0.09934f, 0.09934f, 0.00605f, 0.00335f, 0.0f, 0.0f, 60.0f, 50.0f, 20.0f, 20.0f, 1.0f, 1.0f, 0.12f, 0.25f, 0.48f, 0.5f, 2, 5);
        Add(weapons, "weapon_m4a1", true, false, 1, 0, 38965, 0.09f, 0.09f, 225.0f, 225.0f, 0.0006f, 0.00045f, 0.0041f, 0.00368f, 0.0049f, 0.0049f, 0.09727f, 0.09727f, 0.13788f, 0.122f, 0.007f, 0.00634f, 0.0f, 0.0f, 70.0f, 70.0f, 23.0f, 23.0f, 0.0f, 0.0f, 0.2421f, 0.338941f, 0.332888f, 0.466044f, 2, 5);
        Add(weapons, "weapon_mac10", true, false, 1, 0, 34079, 0.075f, 0.075f, 240.0f, 240.0f, 0.0006f, 0.0006f, 0.00998f, 0.00998f, 0.0133f, 0.0133f, 0.0333f, 0.0333f, 0.01399f, 0.01399f, 0.00476f, 0.00476f, 0.0f, 0.0f, 70.0f, 70.0f, 18.0f, 18.0f, 1.0f, 1.0f, 0.285521f, 0.399729f, 0.285521f, 0.399729f, 2, 5);
        Add(weapons, "weapon_awp", false, false, 1, 0, 4100, 1.455f, 1.455f, 200.0f, 100.0f, 0.0002f, 0.0002f, 0.0606f, 0.0015f, 0.0808f, 0.002f, 0.13383f, 0.13383f, 0.17648f, 0.17648f, 0.05385f, 0.05385f, 0.0f, 0.0f, 20.0f, 20.0f, 78.0f, 25.0f, 15.0f, 2.0f, 0.24671f, 0.34539f, 0.24671f, 0.34539f, 2, 5);
        Add(weapons, "weapon_p90", true, false, 1, 0, 6213, 0.07f, 0.07f, 230.0f, 230.0f, 0.001f, 0.001f, 0.01024f, 0.01024f, 0.01365f, 0.01365f, 0.09008f, 0.09008f, 0.031f, 0.031f, 0.00285f, 0.00285f, 0.0f, 0.0f, 70.0f, 70.0f, 16.0f, 16.0f, 1.0f, 1.0f, 0.265784f, 0.372098f, 0.265784f, 0.372098f, 2, 5);
        Add(weapons, "weapon_aug", true, false, 1, 0, 24204, 0.1f, 0.1f, 220.0f, 150.0f, 0.0005f, 0.0003f, 0.00368f, 0.00311f, 0.0049f, 0.00368f, 0.10599f, 0.10599f, 0.13545f, 0.10545f, 0.00729f, 0.00729f, 0.0f, 0.0f, 60.0f, 60.0f, 24.0f, 16.0f, 0.0f, 0.0f, 0.30552f, 0.429727f, 0.30552f, 0.429727f, 2, 5);
        Add(weapons, "weapon_mp5sd", true, false, 1, 0, 61649, 0.08f, 0.08f, 235.0f, 220.0f, 0.0006f, 0.0006f, 0.0085f, 0.0085f, 0.01f, 0.01f, 0.0596f, 0.0596f, 0.03f, 0.01986f, 0.00218f, 0.00218f, 0.0f, 0.0f, 70.0f, 70.0f, 16.0f, 16.0f, 1.0f, 1.0f, 0.312494f, 0.437491f, 0.312494f, 0.437491f, 2, 5);
        Add(weapons, "weapon_ak47", true, false, 1, 0, 223, 0.1f, 0.1f, 215.0f, 215.0f, 0.0006f, 0.0006f, 0.00481f, 0.00481f, 0.00641f, 0.00641f, 0.14076f, 0.14076f, 0.17506f, 0.17506f, 0.0078f, 0.0078f, 0.0f, 0.0f, 70.0f, 70.0f, 30.0f, 30.0f, 0.0f, 0.0f, 0.305257f, 0.368f, 0.419728f, 0.506f, 2, 5);
        Add(weapons, "weapon_xm1014", true, false, 6, 817955, 24862, 0.35f, 0.35f, 215.0f, 215.0f, 0.038f, 0.038f, 0.00525f, 0.00525f, 0.007f, 0.007f, 0.13083f, 0.13083f, 0.03603f, 0.03603f, 0.00883f, 0.00883f, 0.0f, 0.0f, 20.0f, 20.0f, 80.0f, 80.0f, 20.0f, 20.0f, 0.361835f, 0.506569f, 0.361835f, 0.506569f, 2, 5);
        Add(weapons, "weapon_glock", false, false, 1, 0, 4484, 0.15f, 0.3f, 240.0f, 240.0f, 0.002f, 0.015f, 0.0042f, 0.003f, 0.0056f, 0.0056f, 0.08787f, 0.08787f, 0.01f, 0.01295f, 0.056f, 0.045f, 0.0f, 0.0f, 20.0f, 20.0f, 18.0f, 30.0f, 0.0f, 5.0f, 0.2f, 0.2f, 0.33f, 0.33f, 0, 5);
        Add(weapons, "weapon_bizon", true, false, 1, 0, 36387, 0.08f, 0.08f, 240.0f, 240.0f, 0.001f, 0.001f, 0.0105f, 0.0105f, 0.014f, 0.014f, 0.03347f, 0.03347f, 0.02757f, 0.02757f, 0.00288f, 0.00288f, 0.0f, 0.0f, 70.0f, 70.0f, 18.0f, 18.0f, 1.0f, 1.0f, 0.236837f, 0.331572f, 0.236837f, 0.331572f, 2, 5);
        Add(weapons, "weapon_mag7", false, false, 8, 19899236, 12518, 0.85f, 0.85f, 225.0f, 225.0f, 0.04f, 0.04f, 0.00525f, 0.00525f, 0.007f, 0.007f, 0.05009f, 0.05009f, 0.01599f, 0.01599f, 0.01119f, 0.01119f, 0.0f, 0.0f, 20.0f, 20.0f, 165.0f, 165.0f, 25.0f, 25.0f, 0.285521f, 0.399729f, 0.285521f, 0.399729f, 2, 5);
        Add(weapons, "weapon_negev", true, false, 1, 0, 57966, 0.075f, 0.075f, 150.0f, 150.0f, 0.002f, 0.002f, 0.00763f, 0.00763f, 0.01017f, 0.01017f, 0.29223f, 0.29223f, 0.15914f, 0.15914f, 0.03f, 0.00337f, 0.0f, 0.0f, 0.0f, 0.0f, 20.0f, 20.0f, 2.0f, 2.0f, 0.25f, 0.3f, 0.08f, 0.1f, 9, 12);
        Add(weapons, "weapon_sawedoff", false, false, 8, 9571223, 1089, 0.85f, 0.85f, 210.0f, 210.0f, 0.062f, 0.062f, 0.00525f, 0.00525f, 0.007f, 0.007f, 0.0577f, 0.0577f, 0.0168f, 0.0168f, 0.00972f, 0.00972f, 0.0f, 0.0f, 20.0f, 20.0f, 143.0f, 143.0f, 22.0f, 22.0f, 0.328941f, 0.460517f, 0.328941f, 0.460517f, 2, 5);
        Add(weapons, "weapon_tec9", false, false, 1, 0, 789, 0.12f, 0.12f, 240.0f, 240.0f, 0.002f, 0.0018f, 0.00368f, 0.00727f, 0.0049f, 0.00903f, 0.07978f, 0.07978f, 0.00381f, 0.00381f, 0.045f, 0.03688f, 0.0f, 0.0f, 60.0f, 60.0f, 23.0f, 23.0f, 3.0f, 3.0f, 0.315f, 0.391f, 0.315f, 0.391f, 3, 10);
        Add(weapons, "weapon_taser", false, false, 1, 0, 687, 0.15f, 0.3f, 230.0f, 230.0f, 0.0f, 0.0f, 0.05f, 0.05f, 0.06f, 0.06f, 0.01f, 0.01f, 0.013f, 0.013f, 0.05f, 0.05f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0, 0);
        Add(weapons, "weapon_hkp2000", false, false, 1, 0, 5426, 0.17f, 0.17f, 240.0f, 240.0f, 0.002f, 0.0015f, 0.00368f, 0.00368f, 0.0049f, 0.0049f, 0.09448f, 0.09448f, 0.013f, 0.01387f, 0.05f, 0.01315f, 0.0f, 0.0f, 0.0f, 0.0f, 26.0f, 26.0f, 0.0f, 0.0f, 0.291277f, 0.349532f, 0.291277f, 0.349532f, 3, 10);
        Add(weapons, "weapon_mp7", true, false, 1, 0, 61649, 0.08f, 0.08f, 220.0f, 220.0f, 0.0006f, 0.0006f, 0.0085f, 0.0085f, 0.01f, 0.01f, 0.0596f, 0.0596f, 0.01986f, 0.01986f, 0.00218f, 0.00218f, 0.0f, 0.0f, 70.0f, 70.0f, 16.0f, 16.0f, 1.0f, 1.0f, 0.312494f, 0.437491f, 0.312494f, 0.437491f, 2, 5);
        Add(weapons, "weapon_mp9", true, false, 1, 0, 50729, 0.07f, 0.07f, 240.0f, 240.0f, 0.0006f, 0.0006f, 0.008f, 0.008f, 0.009f, 0.009f, 0.05f, 0.05f, 0.02904f, 0.02904f, 0.0037f, 0.0037f, 0.0f, 0.0f, 70.0f, 70.0f, 21.0f, 21.0f, 1.0f, 1.0f, 0.184207f, 0.25789f, 0.184207f, 0.25789f, 2, 5);
        Add(weapons, "weapon_nova", false, false, 9, 17514, 7763, 0.88f, 0.88f, 220.0f, 220.0f, 0.04f, 0.04f, 0.00525f, 0.00525f, 0.007f, 0.007f, 0.12631f, 0.12631f, 0.03675f, 0.03675f, 0.00972f, 0.00972f, 0.0f, 0.0f, 20.0f, 20.0f, 143.0f, 143.0f, 22.0f, 22.0f, 0.328941f, 0.460517f, 0.328941f, 0.460517f, 2, 5);
        Add(weapons, "weapon_p250", false, false, 1, 0, 9788, 0.15f, 0.3f, 240.0f, 240.0f, 0.002f, 0.002f, 0.00683f, 0.00683f, 0.0091f, 0.0091f, 0.09296f, 0.09296f, 0.02f, 0.01341f, 0.05245f, 0.05245f, 0.0f, 0.0f, 10.0f, 10.0f, 26.0f, 26.0f, 3.0f, 3.0f, 0.287823f, 0.345388f, 0.287823f, 0.345388f, 3, 10);
        Add(weapons, "weapon_scar20", true, false, 1, 0, 19364, 0.25f, 0.25f, 215.0f, 120.0f, 0.0003f, 0.0003f, 0.01935f, 0.0015f, 0.0258f, 0.002f, 0.15377f, 0.15377f, 0.15048f, 0.15048f, 0.01861f, 0.01861f, 0.0f, 0.0f, 30.0f, 30.0f, 31.0f, 31.0f, 4.0f, 4.0f, 0.388808f, 0.544331f, 0.388808f, 0.544331f, 2, 5);
        Add(weapons, "weapon_sg556", true, false, 1, 0, 43500, 0.11f, 0.11f, 210.0f, 150.0f, 0.0006f, 0.0003f, 0.00381f, 0.00305f, 0.00581f, 0.00381f, 0.109f, 0.109f, 0.13601f, 0.13601f, 0.00795f, 0.0092f, 0.0f, 0.0f, 60.0f, 60.0f, 28.0f, 19.0f, 2.0f, 2.0f, 0.379204f, 0.452886f, 0.379204f, 0.452886f, 2, 5);
        Add(weapons, "weapon_ssg08", false, false, 1, 0, 1278, 1.25f, 1.25f, 230.0f, 230.0f, 0.00028f, 0.00023f, 0.02378f, 0.0028f, 0.0317f, 0.003f, 0.00572f, 0.00572f, 0.12345f, 0.12345f, 0.02292f, 0.02292f, 0.0f, 0.0f, 20.0f, 20.0f, 33.0f, 25.0f, 15.0f, 2.0f, 0.055783f, 0.142096f, 0.055783f, 0.142096f, 2, 5);
        Add(weapons, "weapon_fiveseven", false, false, 1, 0, 33244, 0.15f, 0.3f, 240.0f, 240.0f, 0.002f, 0.002f, 0.00683f, 0.00683f, 0.0091f, 0.0091f, 0.0897f, 0.0897f, 0.04f, 0.01341f, 0.025f, 0.03245f, 0.0f, 0.0f, 5.0f, 5.0f, 25.0f, 25.0f, 4.0f, 4.0f, 0.2f, 0.2f, 0.5f, 0.5f, 0, 5);
        Add(weapons, "weapon_elite", false, false, 1, 0, 24563, 0.12f, 0.12f, 240.0f, 240.0f, 0.002f, 0.002f, 0.00525f, 0.0075f, 0.007f, 0.01f, 0.15842f, 0.15842f, 0.01785f, 0.01785f, 0.01116f, 0.01196f, 0.0f, 0.0f, 20.0f, 20.0f, 27.0f, 27.0f, 4.0f, 4.0f, 0.437491f, 0.524989f, 0.437491f, 0.524989f, 3, 10);
        Add(weapons, "weapon_ump45", true, false, 1, 0, 59299, 0.09f, 0.09f, 230.0f, 230.0f, 0.001f, 0.001f, 0.01007f, 0.01007f, 0.01343f, 0.01343f, 0.03725f, 0.03725f, 0.02876f, 0.02876f, 0.00342f, 0.00342f, 0.0f, 0.0f, 40.0f, 40.0f, 23.0f, 23.0f, 1.0f, 1.0f, 0.249995f, 0.349993f, 0.249995f, 0.349993f, 2, 5);
        Add(weapons, "weapon_m4a1_silencer", true, true, 1, 0, 38965, 0.1f, 0.1f, 225.0f, 225.0f, 0.0006f, 0.0005f, 0.0041f, 0.0041f, 0.0049f, 0.0049f, 0.0997f, 0.0997f, 0.09288f, 0.122f, 0.012f, 0.007f, 0.0f, 0.0f, 65.0f, 65.0f, 25.0f, 21.0f, 3.0f, 0.0f, 0.2421f, 0.338941f, 0.332888f, 0.466044f, 2, 5);
        Add(weapons, "weapon_usp_silencer", false, true, 1, 0, 5426, 0.17f, 0.17f, 240.0f, 240.0f, 0.0025f, 0.0015f, 0.00368f, 0.00368f, 0.0049f, 0.0049f, 0.09448f, 0.09448f, 0.01387f, 0.01387f, 0.071f, 0.052f, 0.0f, 0.0f, 0.0f, 0.0f, 29.0f, 23.0f, 0.0f, 0.0f, 0.291277f, 0.349532f, 0.291277f, 0.349532f, 3, 10);
        Add(weapons, "weapon_cz75a", true, false, 1, 0, 9788, 0.1f, 0.1f, 240.0f, 240.0f, 0.003f, 0.003f, 0.0076f, 0.0076f, 0.01043f, 0.01043f, 0.09296f, 0.09296f, 0.01341f, 0.01341f, 0.035f, 0.025f, 0.0f, 0.0f, 120.0f, 180.0f, 31.0f, 27.0f, 6.0f, 12.0f, 0.2275f, 0.2425f, 0.287823f, 0.345388f, 3, 10);
        Add(weapons, "weapon_revolver", true, false, 1, 0, 12345, 0.5f, 0.4f, 180.0f, 220.0f, 0.00052f, 0.068f, 0.001f, 0.005f, 0.002f, 0.012f, 0.05323f, 0.05323f, 0.0065f, 0.036f, 0.05f, 0.055f, 0.0f, 3.0f, 40.0f, 50.0f, 20.0f, 45.0f, 0.0f, 6.0f, 0.7f, 0.9f, 0.449927f, 0.8112f, 3, 10);
        Add(weapons, "weapon_deagle", false, false, 1, 0, 1454, 0.225f, 0.225f, 230.0f, 230.0f, 0.002f, 0.002f, 0.00218f, 0.00218f, 0.0042f, 0.0042f, 0.04055f, 0.37155f, 0.0481f, 0.0481f, 0.07223f, 0.07223f, 0.0f, 0.0f, 60.0f, 60.0f, 48.200001f, 48.200001f, 18.0f, 18.0f, 0.449927f, 0.8112f, 0.449927f, 0.8112f, 3, 10);
        return weapons;
    }

    private static void Add(Dictionary<string, Cs2RecoilWeapon> weapons, string id,
        bool fullAuto, bool silenced, int bullets, int spreadSeed, int recoilSeed,
        float cycle0, float cycle1, float speed0, float speed1,
        float spread0, float spread1, float crouch0, float crouch1,
        float stand0, float stand1, float jump0, float jump1,
        float move0, float move1, float fire0, float fire1,
        float angle0, float angle1, float angleVar0, float angleVar1,
        float mag0, float mag1, float magVar0, float magVar1,
        float recoveryCrouch, float recoveryStand,
        float recoveryCrouchFinal, float recoveryStandFinal,
        int recoveryStart, int recoveryEnd)
    {
        weapons.Add(id, new Cs2RecoilWeapon
        {
            Id = id,
            FullAuto = fullAuto,
            Silenced = silenced,
            Bullets = bullets,
            SpreadSeed = spreadSeed,
            RecoilSeed = recoilSeed,
            Cycle0 = cycle0,
            Cycle1 = cycle1,
            MaxSpeed0 = speed0,
            MaxSpeed1 = speed1,
            Spread0 = spread0,
            Spread1 = spread1,
            Crouch0 = crouch0,
            Crouch1 = crouch1,
            Stand0 = stand0,
            Stand1 = stand1,
            Jump0 = jump0,
            Jump1 = jump1,
            Move0 = move0,
            Move1 = move1,
            Fire0 = fire0,
            Fire1 = fire1,
            Angle0 = angle0,
            Angle1 = angle1,
            AngleVariance0 = angleVar0,
            AngleVariance1 = angleVar1,
            Magnitude0 = mag0,
            Magnitude1 = mag1,
            MagnitudeVariance0 = magVar0,
            MagnitudeVariance1 = magVar1,
            RecoveryCrouch = recoveryCrouch,
            RecoveryStand = recoveryStand,
            RecoveryCrouchFinal = recoveryCrouchFinal,
            RecoveryStandFinal = recoveryStandFinal,
            RecoveryStart = recoveryStart,
            RecoveryEnd = recoveryEnd
        });
    }
}
