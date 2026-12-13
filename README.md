# Traumatic Presence

A client-side C# Barotrauma mod that adds Rich Presence support to various bits of the aforementioned game via [DiscordRPC](https://github.com/Lachee/discord-rpc-csharp). Steam's enhanced rich presence can't really be toyed around with as much as Discord's.

## Displays:
- Main Menu
- Boss encounters
- Sub name
- Biome
- Gamemode
- Round missions
- Player count
- PvP Mode info (Team scores/Chosen subs if there is no score.)
- Character info such as the role icon, name of the role, cause of death, chosen faction(PvP)
- Whether you appear to be spectating or not
- Submarine editor to some extent.

Modded roles are supported but the icons have to be added in manually as discord doesn't seem to return anything if an image key is invalid. I'd really like to be wrong though. Oh and the icons have to be 512x512.

# Localization

Should be as simple as making a localization file and referencing it as Texts within filelist.xml. Some strings are fetched directly from basegame if they fit perfectly.
Some custom localization strings, if missing, fall back to a basegame equivalent if there's one that's good enough.

# Building
Either through Rider/VS or simply via dotnet commands. This project *doesn't* use LuaCsForBarotrauma anymore so it is quite simple.
```
dotnet build
# alternatively:
dotnet build -p:ModDeployDir="/whereverYourLocalModsIsLocated"
```
Steamworks references differ between OSes so there are multiple plugin assemblies

The code's probably not the greatest but it functions.