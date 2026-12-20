# Bottom Visualizer Desktop (Beta)

**🇩🇪 Deutsch · 🇬🇧 English below**

Eigenständiges Windows-Programm für den Bottom Visualizer – **ohne Lively**. Ersetzt den Desktop-Hintergrund,
läuft im Infobereich der Taskleiste und benutzt denselben Visualizer wie die Lively-Version (Ordner `../wallpaper`).

> **Beta:** Stufe 1. Gebaut und mit nachgebildeten Daten getestet, aber noch nicht auf vielen Windows-Systemen.
> Rückmeldungen bitte als Issue.

## Funktionen

| | |
|---|---|
| 🖥️ **Desktop-Hintergrund** | Liegt hinter den Desktop-Symbolen wie ein Hintergrundbild. Beim Beenden kommt das normale Windows-Hintergrundbild zurück. |
| 🖥️🖥️ **Mehrere Bildschirme** | *Nur Hauptbildschirm*, *auf allen duplizieren* oder *ausgewählte Bildschirme*. Jeder Bildschirm wird in seiner eigenen Auflösung gezeichnet, nichts wird gestreckt. |
| 🎮 **Spiele / Vollbild** | *Weiterlaufen*, *nur den Bildschirm mit dem Spiel pausieren* oder *alle pausieren*. Pausiert = keine Last. |
| 🎚️ **Einstellungen** | Eigenes Fenster mit denselben sieben Gruppen wie in Lively, Änderungen wirken sofort auf allen Bildschirmen. |
| 💾 **Sicherung** | Einstellungen als Datei exportieren und importieren. Automatische Sicherung bei jedem Schließen des Einstellungsfensters (die letzten 20). |
| 🔊 **Audio** | Systemton direkt abgreifen, Audiogerät wählbar, Gerätewechsel wird erkannt. Feinere Bass-Auflösung als in Lively (≈ 12 Hz). Töne unter 30 Hz (z. B. Wachhalte-Töne für Lautsprecher) landen im untersten Band, das standardmäßig ausgeblendet ist. |
| 🚀 **Autostart** | *Mit Windows starten* per Häkchen im Tray-Menü. |

## Installation

1. `BottomVisualizer-Desktop-win-x64.zip` herunterladen und in einen Ordner entpacken, z. B. `%LOCALAPPDATA%\BottomVisualizer-App`.
2. `BottomVisualizer.exe` starten. Kein Installer, keine Adminrechte, kein .NET nötig.
3. Rechtsklick auf das Symbol im Infobereich → Menü. Doppelklick → Einstellungen.
4. Lively vorher beenden, sonst liegen zwei Hintergründe übereinander.

Voraussetzung: Windows 10 oder 11 mit **Microsoft Edge WebView2 Runtime** (bei Windows 10/11 normalerweise vorinstalliert).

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

Standalone Windows app for the Bottom Visualizer – **no Lively needed**. Replaces the desktop background, lives in the
notification area and uses the same visualizer as the Lively version.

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
