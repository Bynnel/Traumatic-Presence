using Barotrauma;
using Barotrauma.Plugins;
using Barotrauma.Steam;
using DiscordRPC;
using Steamworks;
using Steamworks.Data;

namespace TraumaticPresence;

public sealed class Plugin : IBarotraumaPlugin
{
    private readonly DateTime started = DateTime.UtcNow;
    private DiscordRpcClient? rpc;
    private Presence? lastPresence;
    private string? lastError;
    private float refreshIn;
    private bool loaded;
    private bool grouped;

    public void Init()
    {
        var hooks = PluginServiceProvider.GetService<ISimpleHookService>();
        hooks.RegisterHook<PluginRoundStartedDelegate>(_ => refreshIn = 0);
        hooks.RegisterHook<PluginMultiplayerRoundStartedDelegate>(_ => refreshIn = 0);
        hooks.RegisterHook<PluginMidRoundSyncReceiveCompletedDelegate>(() => refreshIn = 0);
        // ReadSpawnData adds the crew member before assigning Client.Character and Character.Controlled.
        // Request a refresh on the next game update instead of reading ownership inside the hook.
        hooks.RegisterHook<PluginCrewChangedDelegate>((_, _) => refreshIn = 0);
        hooks.RegisterHook<PluginRoundEndedDelegate>(RoundEnded);
        hooks.RegisterHook<PluginOnPostUpdateDelegate>(Update);
        SteamMatchmaking.OnLobbyEntered += LobbyEntered;
    }

    public void OnContentLoaded()
    {
        loaded = true;
        DebugConsole.NewMessage("[Traumatic Presence] Mod's loaded.");
    }

    private void Update(float deltaTime)
    {
        if (!loaded || (refreshIn -= deltaTime) > 0 || Screen.Selected is null) { return; }
        // Sample the HUD and player list on the game thread, never from an RPC callback.
        // 1.5/2 seconds should be enough to stop the RPC connection from imploding.
        refreshIn = 2;
        try
        {
            // Keep the departure/arrival summary while the next campaign level loads.
            if (GameMain.Instance.LoadingScreenOpen || GameMain.Client?.RoundStarting == true) { return; }
            if (Screen.Selected == GameMain.GameScreen)
            {
                if (GameMain.GameSession is not { IsRunning: true, RoundEnding: false } session) { return; }
                if (GameMain.Client is { } client && (!client.GameStarted || client.MidRoundSyncing)) { return; }
                Publish(Presence.InRound(session));
            }
            else if (Presence.Menu() is { } menu)
            {
                Publish(menu);
            }
        }
        catch (Exception ex) { Report(ex); }
    }

    private void RoundEnded(GameSession session)
    {
        if (!loaded || Screen.Selected != GameMain.GameScreen || lastPresence is null) { return; }
        try
        {
            // Hiding the missions icon since the round is over.
            Publish(lastPresence with { Details = Presence.Summary(session), SmallKey = null, SmallText = null });
        }
        catch (Exception ex) { Report(ex); }
    }

    /// <summary>
    /// Sets mid-round presence data. It's not really mid-round anymore.
    /// </summary>
    private void Publish(Presence presence)
    {
        if (presence == lastPresence) { return; }
        var payload = presence.ToRpc(started);
        rpc ??= new DiscordRpcClient("1274111447323906088") { SkipIdenticalPresence = true };
        if (!rpc.IsInitialized && !rpc.Initialize()) { throw new InvalidOperationException("Discord RPC failed to initialize."); }
        rpc.SetPresence(payload);
        lastPresence = presence;
        lastError = null;
#if DEBUG
        string party = payload.Party is { } p ? $" | party {p.Size}/{p.Max}" : string.Empty;
        DebugConsole.NewMessage($"[Traumatic Presence] SetPresence: {payload.State} | {payload.Details} | " +
            $"{payload.Assets.LargeImageKey}: {payload.Assets.LargeImageText} | " +
            $"{payload.Assets.SmallImageKey}: {payload.Assets.SmallImageText}{party}");
#endif
    }

    private void Report(Exception ex)
    {
        if (lastError == ex.Message) { return; }
        lastError = ex.Message;
        DebugConsole.NewMessage($"[Traumatic Presence] {ex}");
    }

    // Steam P2P lobbies only. We can group players, but Steam's enhanced rich presence needs
    // localization tokens set up by the game's developers, so we can't just pass the Discord status.
    // https://partner.steamgames.com/doc/api/ISteamFriends#richpresencelocalization
    private void LobbyEntered(Lobby lobby)
    {
        if (!SteamManager.IsInitialized) { return; }
        try
        {
            grouped = lobby.MemberCount > 1;
            SteamFriends.SetRichPresence("steam_player_group", grouped ? lobby.Id.ToString() : null!);
            SteamFriends.SetRichPresence("steam_player_group_size", grouped ? lobby.MemberCount.ToString() : null!);
        }
        catch (Exception ex) { Report(ex); }
    }

    public void Dispose()
    {
        // Barotrauma automatically removes the simple hooks on unload.
        loaded = false;
        SteamMatchmaking.OnLobbyEntered -= LobbyEntered;
        try { rpc?.Dispose(); }
        catch (Exception ex) { Report(ex); }
        rpc = null;
        if (grouped && SteamManager.IsInitialized)
        {
            SteamFriends.SetRichPresence("steam_player_group", null!);
            SteamFriends.SetRichPresence("steam_player_group_size", null!);
        }
    }
}
