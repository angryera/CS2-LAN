using System;
using System.Text;

/// <summary>Host-owned LAN rules. Copy at session boundaries to prevent UI mutation.</summary>
[Serializable]
public sealed class Cs2LanHostOptions
{
    public const int DefaultMaxPlayers = 10;
    public const int MinPlayers = 2;
    public const int MaxPlayers = 10;
    public const int MaxServerNameLength = 48;
    public const int MaximumServerNameBytes = MaxServerNameLength * 3;
    public const string DefaultServerName = "CS2 LAN Server";

    public string ServerName = DefaultServerName;
    public int PlayerLimit = DefaultMaxPlayers;
    public bool FriendlyFire;

    public Cs2LanHostOptions ValidatedCopy()
    {
        StringBuilder name = new StringBuilder(MaxServerNameLength);
        string source = (ServerName ?? string.Empty).Trim();
        for (int i = 0; i < source.Length && name.Length < MaxServerNameLength; i++)
        {
            char value = source[i];
            // Server names are displayed in rich-text UI and sent as strict UTF-8.
            if (char.IsControl(value) || value == '<' || value == '>') continue;
            if (char.IsHighSurrogate(value))
            {
                if (i + 1 < source.Length && char.IsLowSurrogate(source[i + 1]) &&
                    name.Length + 2 <= MaxServerNameLength)
                {
                    name.Append(value);
                    name.Append(source[++i]);
                }
                continue;
            }
            if (!char.IsLowSurrogate(value)) name.Append(value);
        }
        string validatedName = name.ToString().Trim();
        return new Cs2LanHostOptions
        {
            ServerName = validatedName.Length > 0 ? validatedName : DefaultServerName,
            PlayerLimit = Math.Max(MinPlayers, Math.Min(MaxPlayers, PlayerLimit)),
            FriendlyFire = FriendlyFire
        };
    }
}
