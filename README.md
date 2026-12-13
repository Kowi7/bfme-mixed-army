# BFME - Mixed Army (SuM2 Mod-Tool)

Kleines Windows-Tool für **Die Schlacht um Mittelerde II** (BFME2) mit Patch **BT2DC 1.09 v3.1**.
*(English summary below.)*

## Funktionen

- **Armee 2** – die Handicap-Spalte im Gefechtsmenü wird zur Spalte „Armee 2“.
  Das zweite Volk bringt zwei eigene Bauherren mit; Festung, Helden und Zauberbuch kommen von der ersten Armee.
  Funktioniert auch für Bots. Mit **„Alle Völker“** gibt es je einen Bauherrn von jedem Volk.
- **Festungen unbegrenzt** – entfernt das Festungs-Limit von Patch 1.09.
- **Truppenlimit** (Kommandopunkte) für die Kampagne, inklusive der Missionsskripte.
  Im Gefecht gibt es dafür schon die eingebaute Regel „Kommandeurspunkte-Faktor“.
- **Workshop-Export** – erzeugt die fertigen Dateien für einen Eintrag im BFME Workshop / All-in-One-Launcher,
  ohne den Spielordner zu verändern.

Namen der kombinierten Völker gibt es in 10 Sprachen (alle Patch-Sprachen außer Russisch).

## Voraussetzungen

- SuM2 mit Patch BT2DC 1.09 v3.1 (z. B. über den BFME All-in-One-Launcher)
- Für „Armee 2“: das **1.09 Singleplayer Addon** (`game.dat`, MD5 `c05b449bac520862a259b62fe0ae0b2f`).
  Andere `game.dat`-Versionen werden erkannt und nicht angefasst; dann landen die Kombinationen als
  eigene Völker in der Armee-Liste.

## Benutzung

1. `SuM2_ModTool.exe` starten (fragt nach Administratorrechten, weil der Spielordner unter *Programme* liegt).
2. Spielordner wählen (wird meist automatisch gefunden), Häkchen setzen, **Anwenden**.
3. **Original wiederherstellen** entfernt alles wieder und stellt die `game.dat` aus der Sicherung her.

Das Spiel muss beim Anwenden geschlossen sein.

### Was verändert wird

| Datei im Spielordner | Inhalt |
|---|---|
| `!!!_Kommandopunkte.big` | geänderte INI-Dateien und Karten (Override-Archiv, Originale bleiben unberührt) |
| `lang\<Sprache>zzz_Kommandopunkte.big` | Namen und Texte |
| `game.dat` | nur für „Armee 2“; Sicherung als `game.dat.kp-original` |

### Hinweise

- Im Workshop-Eintrag ist das Singleplayer Addon bereits enthalten – nicht zusätzlich aktivieren.
- Nach einem Patch-Update neu anwenden bzw. neu exportieren.
- Im Mehrspieler brauchen alle dieselben Dateien.

## Bauen

Nur das .NET Framework 4 ist nötig (bei Windows dabei), kein Visual Studio:

```powershell
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe -nologo -target:winexe -optimize -win32manifest:app.manifest -r:System.Windows.Forms.dll -r:System.Drawing.dll -out:SuM2_ModTool.exe SuM2_Kommandopunkte.cs
```

Kommandozeile (ohne Fenster): `--apply`, `--remove`, `--export ZIELORDNER` mit Optionen
`--dir`, `--start`, `--max`, `--ai`, `--forts`, `--combos`, `--no-troops`.

## Wie „Armee 2“ funktioniert

- Für jede Kombination aus erstem und zweitem Volk wird ein eigenes `PlayerTemplate` erzeugt
  (Festung/Helden/Zauberbuch vom ersten Volk, Bauherren von beiden).
- Ein kleiner Patch in `game.dat` füllt die Handicap-Liste mit den Völkern, blendet die Kombinationen in
  der Armee-Liste und bei „Zufall“ aus und setzt beim Spielstart aus Armee 1 + Armee 2 die passende Kombination.

## English summary

Small Windows tool for BFME2 (patch BT2DC 1.09 v3.1): turns the skirmish *Handicap* column into
**“Army 2”** (second faction adds two of its builders, “All factions” adds one builder of every faction,
works for bots too), removes the 1.09 fortress limit, raises the campaign command point limit, and exports
ready-made files for a BFME Workshop entry. “Army 2” patches `game.dat` and requires the 1.09 Singleplayer
Addon version (MD5 `c05b449bac520862a259b62fe0ae0b2f`). “Restore original” undoes everything.

Not affiliated with EA or the BT2DC patch team. This repository contains only the tool's source code –
no game files.
