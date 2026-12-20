# Bottom Visualizer Desktop (Beta)

**🇩🇪 Deutsch · 🇬🇧 English below**

Eigenständiges Windows-Programm für den Bottom Visualizer – **ohne Lively**. Ersetzt den Desktop-Hintergrund
und läuft im Infobereich der Taskleiste. Ab Version 0.2 zeichnet es **nativ mit Direct2D** direkt über die
Grafikkarte, ohne Browser im Hintergrund. Die Visualizer-Logik ist eine direkte Übertragung der Lively-Version
(`../wallpaper/main.js`) nach C#; Regler, Gruppen und Presets kommen aus denselben Dateien.

> **Beta.** Gebaut und mit nachgebildeten Daten getestet, aber noch nicht auf vielen Windows-Systemen.
> Rückmeldungen bitte als Issue.

| | Lively / WebView2 | Desktop 0.2 nativ |
|---|---|---|
| Zeichnen | Browser-Kern (Chromium) pro Bildschirm | Direct2D, ein Prozess für alle Bildschirme |
| Einstellungsfenster | – | WebView2, nur solange es offen ist |
| Speicher (gemessen, 1 Bildschirm 4K) | 200–400 MB | **≈ 89 MB** |
| CPU (gemessen) | 0,2–8 % | **≈ 0,1 %** |

## Funktionen

| | |
|---|---|
| 🖥️ **Desktop-Hintergrund** | Liegt hinter den Desktop-Symbolen wie ein Hintergrundbild. Beim Beenden kommt das normale Windows-Hintergrundbild zurück. |
| 🖥️🖥️ **Mehrere Bildschirme** | *Nur Hauptbildschirm*, *auf allen duplizieren* oder *ausgewählte Bildschirme*. Jeder Bildschirm wird in seiner eigenen Auflösung gezeichnet, nichts wird gestreckt. |
| 🎮 **Spiele / Vollbild** | *Weiterlaufen*, *nur den Bildschirm mit dem Spiel pausieren* oder *alle pausieren*. Pausiert = keine Last. |
| 🎚️ **Einstellungen** | Eigenes Fenster mit denselben sieben Gruppen wie in Lively, Änderungen wirken sofort auf allen Bildschirmen. |
| 💾 **Sicherung** | Drei Speicherplätze (Gruppe 6), Presets, Export und Import als Datei, automatische Sicherung bei jedem Schließen des Einstellungsfensters (die letzten 20). |
| 🔊 **Audio** | Systemton direkt abgreifen, Audiogerät wählbar, Gerätewechsel wird erkannt. Feinere Bass-Auflösung als in Lively (≈ 12 Hz). Töne unter 30 Hz (z. B. Wachhalte-Töne für Lautsprecher) landen im untersten Band, das standardmäßig ausgeblendet ist. |
| 🚀 **Autostart** | *Mit Windows starten* per Häkchen im Tray-Menü. |
| 🌧️ **Regen-Szene** | Eigener Stil statt der Balken: dein Bild als Kulisse mit Regen in zwei Ebenen, der auf dem Pflaster der Gasse aufschlägt, ziehenden Wolken, Laterne und Bäumen im Wind, Laternenschein, schimmernden Spiegelungen und **Blitzen bei harten Kicks** hinten über Wald und Himmel. Regen und Wind werden mit der Musik stärker. Umschalten über *Darstellung* im Tray-Menü oder in Gruppe 8. |
| 🛡️ **Wächter** | Hängt das Zeichnen oder die Oberfläche länger als 20–30 Sekunden oder stürzt das Programm ab, startet es sich selbst neu. |

## Eigene Szene

*Darstellung* auf *Regen-Szene* stellen (Tray-Menü oder Gruppe 8). Mitgeliefert ist `regennacht.jpg`.
Eigene Bilder (JPG/PNG) in den Ordner `scenes` neben `BottomVisualizer.exe` legen und in Gruppe 8 auswählen.
Eine Datei mit gleichem Namen und Endung `.json` beschreibt, wo im Bild Laternen, Himmel und Boden liegen
(alle Werte relativ zum Bild, 0 = links/oben, 1 = rechts/unten):

```json
{
  "lamps": [ { "x": 0.376, "y": 0.295, "r": 0.11, "color": "#ffb347" } ],
  "sky":  { "x0": 0.33, "y0": 0.0, "x1": 0.82, "y1": 0.28 },
  "back": { "x0": 0.36, "y0": 0.0, "x1": 0.80, "y1": 0.40 },
  "ground": 0.70,
  "street": [ [0.47, 0.70], [0.585, 0.70], [0.86, 1.0], [0.30, 1.0] ],
  "reflections": [ { "x": 0.50, "y0": 0.72, "y1": 1.0, "w": 0.035, "color": "#ffb347" } ],
  "sway": [
    { "x0": 0.325, "y0": 0.15, "x1": 0.425, "y1": 0.43, "px": 0.376, "py": 0.155, "angle": 1.6, "speed": 0.9 },
    { "x0": 0.40, "y0": 0.12, "x1": 0.78, "y1": 0.48, "shift": 0.0025, "speed": 0.6 }
  ]
}
```

| Eintrag | Bedeutung |
|---|---|
| `lamps` | Leuchtende Laternen (Mitte, Radius, Farbe) |
| `sky` | Bereich für ziehende Wolken |
| `back` | Hinterer Bereich (Wald und Himmel): nur hier schlagen Blitze ein und leuchten auf |
| `ground` | Ab dieser Höhe liegt der Boden; dort landen die Regentropfen (ferne weiter oben, nahe weiter unten) |
| `street` | Eckpunkte der Straße (z. B. Pflaster der Gasse). Nur hier spritzen Tropfen auf; daneben fallen sie hinter Pflanzen und Dächer |
| `reflections` | Schimmernde Lichtstreifen auf nassem Boden |
| `sway` | Bildteile, die sich im Wind bewegen: `angle` = Pendeln in Grad um den Aufhängepunkt `px`/`py` (z. B. Laterne), `shift` = seitliches Wiegen (z. B. Baumwipfel) |

Ohne `.json` gibt es Regen, Wolken im oberen Drittel und Blitze, aber keinen Laternenschein und keine Bewegung im Bild.

## Installation

1. `BottomVisualizer-Desktop-win-x64.zip` herunterladen und in einen Ordner entpacken, z. B. `%LOCALAPPDATA%\BottomVisualizer-App`.
2. `BottomVisualizer.exe` starten. Kein Installer, keine Adminrechte, kein .NET nötig.
3. Rechtsklick auf das Symbol im Infobereich → Menü. Doppelklick → Einstellungen.
4. Lively vorher beenden, sonst liegen zwei Hintergründe übereinander.

Voraussetzung: Windows 10 oder 11. Für das Einstellungsfenster die **Microsoft Edge WebView2 Runtime** (bei Windows 10/11 normalerweise vorinstalliert).

Nicht in der nativen Version: Hintergrundbild und interne Render-Auflösung (beides Browser-Funktionen, im Einstellungsfenster ausgeblendet).

Windows SmartScreen kann beim ersten Start warnen, weil das Programm nicht signiert ist: *Weitere Informationen → Trotzdem ausführen*.

## Dateien

| Ort | Inhalt |
|---|---|
| `%APPDATA%\BottomVisualizer\settings.json` | Einstellungen |
| `%APPDATA%\BottomVisualizer\backups\` | Automatische Sicherungen |
| `%LOCALAPPDATA%\BottomVisualizer\log.txt` | Logbuch für Fehlersuche |

Deinstallieren: *Mit Windows starten* abhaken, Programm beenden, Ordner löschen.

## Bauen

```
cd desktop
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o publish
```

Braucht das .NET 8 SDK. Baut auch unter Linux (über die Framework-Referenz auf Windows Forms).

---

## 🇬🇧 English

Standalone Windows app for the Bottom Visualizer – **no Lively needed**. Replaces the desktop background and lives in
the notification area. Since 0.2 it renders **natively with Direct2D** – no browser running in the background. The
visualizer logic is a direct C# port of the Lively version; settings and presets come from the same files.

- **Desktop background** behind the icons; the normal wallpaper comes back on exit.
- **Multiple displays:** primary only, duplicate on all, or selected displays – each rendered at its own resolution.
- **Games / fullscreen:** keep running, pause that display only, or pause all.
- **Settings window** with the same seven groups as in Lively, live on all displays.
- **Backup:** export/import settings as a file, automatic backups (last 20).
- **Audio:** system sound via WASAPI loopback, selectable device, ~12 Hz bass resolution; tones below 30 Hz go to the
  lowest band, which is hidden by default.
- **Start with Windows** from the tray menu.

Install: unzip `BottomVisualizer-Desktop-win-x64.zip`, run `BottomVisualizer.exe`, right-click the tray icon.
Requires Windows 10/11 with the WebView2 Runtime. Quit Lively first.
