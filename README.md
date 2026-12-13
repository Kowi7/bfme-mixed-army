# BFME - Mixed Army

Small Windows tool for **The Battle for Middle-earth II** (BFME2) with patch **BT2DC 1.09 v3.1**.

## Features

- **Army 2** – the Handicap column in the skirmish setup becomes an "Army 2" column.
  The second faction adds two of its builders; fortress, heroes and spellbook come from the first army.
  **"All factions"** adds one builder of every faction. Bots can use Army 2 too: they build a mixed base
  (barracks and towers of all their factions, each built by the matching builder), recruit units of all
  their factions and build the second faction's economy building. A further fortress (AI "structure
  creep") is always another faction's fortress.
- **Unlimited fortresses** – removes the fortress limit introduced by patch 1.09.
- **Troop limit** (command points) for the campaign, including the mission scripts.
  In skirmish the game already has the built-in rule "Command Point Factor".
- **Workshop export** – creates the finished files for a BFME Workshop / All-in-One Launcher entry
  without touching the game folder.

Names of the combined factions are localized in 10 languages (all patch languages except Russian,
which uses a different string format).

## Requirements

- BFME2 with patch BT2DC 1.09 v3.1 (e.g. via the BFME All-in-One Launcher)
- For "Army 2": the **1.09 Singleplayer Addon** (`game.dat`, MD5 `c05b449bac520862a259b62fe0ae0b2f`).
  Other `game.dat` versions are detected and left alone; the combinations then appear as separate
  factions in the army list instead.

## Usage

1. Start `SuM2_ModTool.exe` (asks for administrator rights because the game folder is under *Program Files*).
2. Pick the game folder (usually detected automatically), tick the options, click **Anwenden** (Apply).
3. **Original wiederherstellen** (Restore original) removes everything and restores `game.dat` from the backup.

The game must be closed while applying. The tool's interface is in German.

### What gets changed

| File in the game folder | Contents |
|---|---|
| `!!!_Kommandopunkte.big` | modified INI files and maps (override archive, original files stay untouched) |
| `lang\<Language>zzz_Kommandopunkte.big` | names and texts |
| `game.dat` | only for "Army 2"; backup as `game.dat.kp-original` |

The workshop export writes one archive per feature instead, so each can be its own workshop entry:
`!!!_MixedArmy.big` (+ `lang\<Language>zzz_MixedArmy.big` and `game.dat`), `!!!_UnlimitedFortresses.big`,
`!!!_CommandPoints.big`. If two features ever modify the same file, the export stops with a message
instead of producing entries that override each other.

### Notes

- The workshop entry already contains the Singleplayer Addon – do not activate both.
- Apply or export again after a patch update.
- In multiplayer all players need the same files.

## Building

Only the .NET Framework 4 is needed (ships with Windows), no Visual Studio:

```powershell
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe -nologo -target:winexe -optimize -win32manifest:app.manifest -r:System.Windows.Forms.dll -r:System.Drawing.dll -out:SuM2_ModTool.exe SuM2_Kommandopunkte.cs
```

Command line (no window): `--apply`, `--remove`, `--export TARGETDIR` with the options
`--dir`, `--start`, `--max`, `--ai`, `--forts`, `--combos`, `--no-troops`.

## How "Army 2" works

- For every combination of first and second faction a separate `PlayerTemplate` is generated
  (fortress/heroes/spellbook from the first faction, builders from both). It keeps the side of the first
  faction: objects carry a side and the skirmish AI only uses objects of its own side.
- Templates sharing a side are not registered as playable, so the game would replace them with the first
  playable faction (Men). The start hook therefore writes the template into the slot directly.
- The skirmish AI army (`ArmyDefinition`) is looked up by side and holds exactly one economy building.
  Every combination gets a copy of the first faction's army with `Side = <combination>`, the economy
  building of the second (next) faction, the units of all its factions (army percentages divided by the
  number of factions) and an `OffensiveBuildings` list with the other factions' fortresses instead of
  the first faction's. A `game.dat` hook remembers each player's template (`Player::init`) and looks up
  the army by the template name first when the AI player is created; normal factions fall back to their side.
- AI base plans (`AIBase`, build list in `Bases\<map>\<map>.bse`, chunk `CastleTemplates`) are looked up
  the same way. Every combination gets mixed copies of the first faction's skirmish bases (8 per pair,
  16 for "All factions"): every barracks-type building and tower becomes the building of the same role of
  one of the combined factions. The production buildings built first go to one faction each, the rest is
  random. The copies only contain the chunks the game reads (a few KB instead of ~1.2 MB).
- The AI gives a building task the closest idle builder and skips the task if that builder cannot build
  it. A `game.dat` hook makes it pick the closest idle builder that can build the task's building
  (`BuildAssistant` check), so every faction's buildings are built by its own builders.
- A small patch in `game.dat` fills the handicap list with the factions, hides the combinations from
  the army list and from "Random", and at game start turns Army 1 + Army 2 into the matching combination.

Not affiliated with EA or the BT2DC patch team. This repository contains only the tool's source code –
no game files.
