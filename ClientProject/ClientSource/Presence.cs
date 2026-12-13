using System.Text;
using Barotrauma;
using DiscordRPC;
using Transition = Barotrauma.CampaignMode.TransitionType;

namespace TraumaticPresence;

internal sealed record Presence(string State, string? Details = null, string LargeKey = "gameicon",
    string? LargeText = null, string? SmallKey = null, string? SmallText = null)
{
    private sealed record Players(string Id, int Size, int Max, bool Public);
    private Players? Group { get; init; } = GetPlayers();

    /// <summary>
    /// Grabs the endpoint of a server for the party ID. In theory it should work for Steam P2P,
    /// Lidgren and the extinct-on-arrival EOS players. Might return 127.0.0.1 for a local server.
    /// Oh, Barotrauma's been removed from Epic Games store LMAO
    /// </summary>
    private static Players? GetPlayers()
    {
        if (GameMain.Client is not { ServerSettings: { } settings } client ||
            client.serverEndpoints.IsDefaultOrEmpty) { return null; }
        int size = client.ConnectedClients.Count();
        if (size == 0) { return null; }
        // Baro sometimes returns 0 for MaxPlayers while loading. RPC won't take a party bigger than its max.
        return new Players(client.serverEndpoints[0].StringRepresentation, size,
            Math.Max(size, settings.MaxPlayers), settings.IsPublic);
    }

    public RichPresence ToRpc(DateTime started) => new()
    {
        State = Limit(State), Details = Limit(Details), Timestamps = new Timestamps(started),
        Assets = new Assets
        {
            LargeImageKey = LargeKey, LargeImageText = Limit(LargeText),
            SmallImageKey = SmallKey, SmallImageText = Limit(SmallText)
        },
        Party = Group is null ? null : new Party
        {
            ID = Group.Id, Size = Group.Size, Max = Group.Max,
            Privacy = Group.Public ? Party.PrivacySetting.Public : Party.PrivacySetting.Private
        }
    };

    // RPC validates UTF-8 byte lengths when properties are assigned.
    private static string? Limit(string? value)
    {
        if (string.IsNullOrEmpty(value)) { return null; }
        if (Encoding.UTF8.GetByteCount(value) <= 128) { return value; }
        Span<byte> buffer = stackalloc byte[125];
        Encoding.UTF8.GetEncoder().Convert(value, buffer, true, out int chars, out _, out _);
        return value[..chars] + "...";
    }

    private static string Text(string key) => TextManager.Get("traumaticpresence." + key).ToString();

    // Being connected doesn't mean we're in the lobby. RoundSummaryScreen is also multiplayer.
    public static Presence? Menu() => Screen.Selected switch
    {
        NetLobbyScreen => new Presence(Text("inserverlobby")),
        SubEditorScreen => new Presence(Text("subeditorstatus"), LargeKey: "subeditor"),
        MainMenuScreen => new Presence(Text("inmenu")),
        _ => null
    };

    public static Presence InRound(GameSession session)
    {
        var combat = session.Missions.OfType<CombatMission>().FirstOrDefault();
        string mode = session.GameMode?.Name.ToString() ?? string.Empty;
        string type = combat?.winCondition switch
        {
            CombatMission.WinCondition.KillCount => "missiontype.OutpostCombat",
            CombatMission.WinCondition.ControlSubmarine => "missiontype.kingofthehull",
            CombatMission.WinCondition.LastManStanding => "missiontype.SubVsSubCombat",
            _ => GameMain.IsMultiplayer ? "multiplayerlabel" : "gamemode.singleplayercampaign"
        };
        string state = session.GameMode is TestGameMode ? Text("subeditorstatus")
            : GameMain.IsSingleplayer && session.Campaign != null ? mode : $"{mode} ({TextManager.Get(type)})";
        // Skip unnamed missions so things like random pirate encounters don't leave a "," at the end.
        string missions = string.Join(", ", session.Missions.Select(m => m.Name.ToString()).Where(n => n.Length > 0));
        string? icon = missions.Length > 0 ? "missionicon" : null;
        var character = Character.Controlled ?? GameMain.Client?.Character;
        // PvP small icon: show the chosen faction instead of the generic missions icon.
        if (combat != null && character?.TeamID is CharacterTeamType.Team1 or CharacterTeamType.Team2)
        {
            int team = character.TeamID == CharacterTeamType.Team1 ? 0 : 1;
            icon = team == 0 ? "coalition" : "jovian";
            missions = $"{CombatMission.teamNames[team]} | {(combat.winCondition == CombatMission.WinCondition.KillCount ? TextManager.Get(type).ToString() : missions)}";
        }
        var (image, tooltip) = CharacterImage(character);
        return new Presence(state, RoundDetails(session, combat), image, tooltip, icon, missions);
    }

    private static string RoundDetails(GameSession session, CombatMission? combat)
    {
        // Track the HUD's health bar for barotraumatising reasons. This also means it won't work
        // in spectator. Ah well. YOU'RE not fighting it anyways.
        var boss = CharacterHUD.bossProgressBars.OfType<CharacterHUD.HealthBar>()
            .LastOrDefault(b => !b.Completed && !b.Interrupted)?.Character;
        if (boss != null)
        {
            return TextManager.GetWithVariables("traumaticpresence.fightingdetails", ("[boss]", boss.DisplayName),
                ("[vitality]", $"{(int)boss.Vitality}/{boss.MaxVitality}")).ToString();
        }
        // KOTH & Deathmatch-like modes have scores. For Sub VS Sub & alike, show the chosen subs.
        if (combat is { HasWinScore: true })
        {
            return TextManager.GetWithVariables("traumaticpresence.pvpScore",
                ("[team1]", CombatMission.teamNames[0]), ("[team1score]", combat.Scores[0].ToString()),
                ("[team2]", CombatMission.teamNames[1]), ("[team2score]", combat.Scores[1].ToString())).ToString();
        }
        if (combat?.subs is [{ } first, { } second])
        {
            return TextManager.GetWithVariables("traumaticpresence.subvsub",
                ("[sub1]", first.Info.DisplayName), ("[sub2]", second.Info.DisplayName)).ToString();
        }
        string sub = session.SubmarineInfo?.DisplayName.ToString() ?? string.Empty;
        // Sub editor tests start a round without generating a level, hence the missing biome.
        if (session.LevelData?.Biome is not { } biome)
        {
            return TextManager.GetWithVariables("traumaticpresence.testingsub", ("[sub]", sub)).ToString();
        }
        if (session.LevelData.Type != LevelData.LevelType.LocationConnection && session.StartLocation is { } start)
        {
            return TextManager.GetWithVariables("traumaticpresence.atoutpost",
                ("[outpost]", start.DisplayName), ("[biome]", biome.DisplayName)).ToString();
        }
        return $"{sub} | {biome.DisplayName}";
    }

    private static (string, string?) CharacterImage(Character? character)
    {
        // No character yet doesn't mean we're spectating. The server can still be sending spawn data.
        if (character is null)
        {
            return GameMain.IsSingleplayer || GameMain.NetLobbyScreen?.Spectating == true
                ? ("spectator", Text("spectating"))
                : ("gameicon", null);
        }
        if (character is { IsDead: true, CauseOfDeath: { } death })
        {
            string cause = death.Affliction?.Name.ToString() ?? death.Type.ToString();
            return ("icon-dead", TextManager.GetWithVariables("traumaticpresence.causeofdeath", ("[causeofdeath]", cause)).ToString());
        }
        if (character.Info?.Job is not { } job) { return ("gameicon", null); }

        // IsMedic matches anything containing "medicaldoctor", including JobsExtended's
        // chiefmedicaldoctor. Give explicit icons priority over the generic medic icon.
        if (JobIcons.TryGetValue(character.JobIdentifier.Value, out var key)) { return (key, job.Name.ToString()); }
        return (character.IsMedic ? "medicaldoctor" : "unknown-role", job.Name.ToString());
    }

    // Job identifier -> Discord asset key. Some idents are renamed for consistency or because
    // they differ a lot from their actual name. Discord doesn't tell us if an image key is invalid.
    private static readonly Dictionary<string, string> JobIcons = new(StringComparer.OrdinalIgnoreCase)
    {
        // Basegame jobs
        { "captain", "captain" },
        { "securityofficer", "securityofficer" },
        { "medicaldoctor", "medicaldoctor" },
        { "engineer", "engineer" },
        { "mechanic", "mechanic" },
        { "assistant", "assistant" },
        // Less standard basegame jobs
        { "watchman", "spectator" },
        { "prisoner", "prisoner" },
        { "vipsecurityofficer", "securityofficer" },
        { "outpostsecurityofficer", "securityofficer" },
        // Hungry Europans
        { "he-chef", "he-chef" },
        // NT addons
        { "surgeon", "surgeon" },
        { "swedic", "swedic" },
        // Husk Acolyte
        { "acolyte", "acolyte" },
        // Scientist job
        { "v_scientist", "v_scientist" },
        // Playable mudraptor (most of them, hopefully. There's an unsettling amount of mudraptor mods.)
        { "PlayerMudraptorJob", "mudraptorjob" },
        // JobsExtended
        { "chief", "chief_of_the_boat" },
        { "executive_officer", "executive_officer" },
        { "navigator", "navigator" },
        { "quartermaster", "quartermaster" },
        { "head_of_security", "head_of_security" }, // space station 13 real
        { "chiefmedicaldoctor", "chief_medical_doctor" },
        { "passenger", "passenger" },
        { "inmate", "je_prisoner" },
        { "janitor", "je_janitor" },
        // MedievalTrauma
        { "vagabond", "vagabond" },
        // Hunter's Husk
        { "PlayerHuskJob", "huskjob" },
        // Barotrauma 40K
        { "magos", "magos" },
        { "skitari", "skitari" },
        { "sororitas", "sororitas" },
        { "engineseer", "engineseer" },
        { "guardsman", "guardsman" },
        // Harlequin
        { "harlequin", "harlequin" },
        // Admiral
        { "admiral", "admiral" }
    };

    // Based off RoundSummary.cs.
    public static string Summary(GameSession session)
    {
        string result = Text("RoundSummaryRoundHasEnded");
        if (session.GameMode is PvPMode)
        {
            string tag = CombatMission.Winner switch
            {
                CharacterTeamType.Team1 => "missionmessage0.outpostdeathmatch",
                CharacterTeamType.Team2 => "missionmessage1.outpostdeathmatch",
                _ => "missionfailure.pvpmission"
            };
            return $"{result} {TextManager.Get(tag)}";
        }
        if (session.CrewManager?.GetCharacters().All(c => c.IsDead || c.IsIncapacitated || (GameMain.IsMultiplayer && c.IsBot)) == true)
        {
            return TextManager.GetWithVariables("traumaticpresence.RoundSummaryGameOver",
                ("[sub]", session.SubmarineInfo?.DisplayName ?? string.Empty)).ToString();
        }
        if (session.Campaign is { } campaign && session.RoundSummary is { } summary)
        {
            var (key, location) = campaign.GetAvailableTransition() switch
            {
                Transition.LeaveLocation => ("Leaving", summary.startLocation),
                Transition.ProgressToNextLocation => ("Progress", summary.endLocation),
                Transition.ProgressToNextEmptyLocation => ("ProgressToEmptyLocation", summary.endLocation),
                Transition.ReturnToPreviousLocation => ("Return", summary.startLocation),
                Transition.ReturnToPreviousEmptyLocation => ("ReturnToEmptyLocation", summary.startLocation),
                _ when Submarine.MainSub is { AtEndExit: true } => ("Progress", summary.endLocation),
                _ => ("Return", summary.startLocation)
            };
            if (location != null)
            {
                result = TextManager.GetWithVariables("traumaticpresence.RoundSummary" + key, ("[location]", location.DisplayName)).ToString();
            }
        }
        int casualties = session.Casualties.Count();
        if (casualties > 0)
        {
            result += " " + TextManager.GetWithVariables("traumaticpresence.roundsummarycasualties", ("[casualties]", casualties.ToString())).ToString();
        }
        return result;
    }
}
