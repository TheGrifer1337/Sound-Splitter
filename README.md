# Sound Splitter by Maximilian

Windows x64 Audio Manager – Entwicklungsstand 0.2.0 (Testversion).

## Funktionen in dieser Entwicklungsfassung

- Wiedergabegeräte zunächst manuell hinzufügen. Keine automatisch angelegten Mixer-Ausgänge; bei der Migration von 0.1.0 wird die alte Ansicht einmalig geleert, ohne Windows-Routen automatisch zu ändern.
- Freie Programme erscheinen in der Seitenleiste mit Originalsymbol aus der ausführbaren Datei, sofern verfügbar. Per Drag & Drop einem Ausgang zuweisen, zwischen Ausgängen verschieben oder zur Seitenleiste zurückziehen (Windows-Standard).
- Kompakte Ausgangskarten und Lautstärkeregler (160 px), gespeicherte manuelle Zuordnungen. Die Anzeige unterscheidet zugewiesene Programme von tatsächlichen Audiositzungen; nicht aktive Programme bleiben als inaktiv sichtbar.
- Masterlautstärke und Stummschaltung pro Ausgang.
- Individuelle Anwendungslautstärke über Windows Core Audio.
- Stummschaltung als eigener Zustand: Der Lautstärkewert wird nicht auf null gesetzt. Beim Aufheben bleibt der letzte Pegel erhalten. Windows verwaltet die Audiositzungslautstärke.
- Anwendungen aus aktiven Audiositzungen auf ausgewählte Wiedergabegeräte oder den Windows-Standard umleiten (experimentell; Windows-internes API).
- Automatische Aktualisierung der Ansicht, lokale Speicherung der sichtbaren Ausgänge und der Update-Einstellung.
- Automatische Update-Suche nach stabilen GitHub Releases beim Programmstart, SHA-256-Prüfung des Installer-Downloads; Windows-UAC kann notwendig sein. Manuelle Suche ebenfalls verfügbar.

## Grenzen / vor Release prüfen

Windows 10 (1809+) / 11, x64. Keine separate Audio-Treiberinstallation. Browser-Tabs innerhalb desselben Browsers lassen sich mit der gegenwärtigen Anwendungserkennung nicht einzeln routen; dafür ist eine separate Browser-Erweiterung erforderlich. Audio-Duplikation ist noch nicht verfügbar. Apps können feste Endpunkte oder exklusiven Modus verwenden und müssen gegebenenfalls neu gestartet werden. Das Entfernen eines Ausgangs setzt nur die in Sound Splitter manuell zugewiesenen Anwendungen auf Windows-Standard zurück; inaktive zugewiesene Apps müssen dafür zunächst mit Audio gestartet werden. Frühere Windows-Routen werden bei der Migration nicht automatisch geändert. Physische Audiogeräte werden dabei nicht deaktiviert. Anwendungen mit mehreren Audiositzungen werden pro ausführbarer Datei gruppiert; die Anzeige nutzt den ersten Sitzungsskalierungswert. Die Schnittstelle für das Routing ist nicht offiziell dokumentiert und kann durch Windows-Updates inkompatibel werden. Eine aktive Sitzung ist nötig, damit eine Anwendung angezeigt werden kann.

## Build

GitHub Actions kompiliert unter Windows und stellt das Installer-Artefakt bereit. Das Setup wird standardmäßig unter C:\Program Files\Sound Splitter installiert, inklusive optionaler Desktop-Verknüpfung und Windows-Deinstallation.

Lokal: .NET 10 SDK und Inno Setup 6 installieren, dann:

    dotnet publish src/SoundSplitter.csproj -c Release -r win-x64 --self-contained true -o publish
    ISCC.exe installer/SoundSplitter.iss

Die Versionsnummer in der Projektdatei muss mit einem Release-Tag (z. B. v0.1.0) übereinstimmen. Ein Tag erzeugt einen Release-Entwurf. Erst nach manuellen Windows-Audiotests und ausdrücklicher Freigabe den Entwurf bei GitHub veröffentlichen. Test-Artefakte werden nicht automatisch an Installationen verteilt.

## Testplan vor Freigabe

1. Installer auf Windows x64 als normaler Nutzer testen, Installationspfad, UAC, Verknüpfung, Start und Deinstallation kontrollieren.
2. Zwei getrennte Wiedergabegeräte mit Browser und Spiel prüfen. Ein drittes Gerät hinzufügen/entfernen.
3. Per-App-Pegel auf 65 % setzen, stumm / wieder laut schalten; 65 % muss erhalten bleiben. Masterlautstärke identisch testen.
4. Leere Startansicht prüfen, zwei Ausgänge hinzufügen, Discord/Opera in der Seitenleiste mit Symbolen prüfen und per Drag & Drop zuweisen, umhängen oder zur Seitenleiste zurückziehen. Bei Bedarf App neu starten; tatsächliches Signal auf beiden Geräten prüfen. Kompakte Regler und gespeicherte Zuordnungen nach Neustart prüfen.
5. Audio-Endpunkt abziehen, wieder verbinden und die gespeicherte Ansicht prüfen.
6. Updates erst mit zwei stabilen Test-Releases prüfen. Abbruch bei fehlender oder falscher Prüfsumme, Prompt bei UAC, kein Downgrade.
7. Bei unbekannten Windows-Versionen Routing-Fehler prüfen. Installer ist noch nicht Authenticode-signiert, Windows SmartScreen kann warnen.

Verwendete Bibliothek: [NAudio](https://github.com/naudio/NAudio), MIT. Die Windows-internen AudioPolicyConfig-ABI-Informationen sind in [EarTrumpet](https://github.com/File-New-Project/EarTrumpet) (MIT) dokumentiert. Keine Audioaufzeichnung oder Cloud-Konten.

0.2.0 wird nach erfolgreichem Windows-Build auf ausdrücklichen Wunsch als reguläres GitHub-Release verteilt. Der virtuelle Audiotreiber ist separat geplant.

## 0.3.0 – Cable-Modus (experimentell)

VB-Audio Virtual Cable muss vom Nutzer bereits separat installiert sein (kein Treiber im Setup). In Sound Splitter einen normalen Standard-Ausgang für freie Programme auswählen, gewünschte Ausgänge hinzufügen und Programme zuweisen; anschließend `CABLE In 16ch (VB-Audio Virtual Cable)` oder entsprechendes CABLE-Eingabegerät als Windows-Standardwiedergabe wählen. Sound Splitter muss geöffnet oder minimiert bleiben. Freie Programme auf dem Cable werden in Echtzeit über einen WASAPI-Loopback im Speicher an den ausgewählten Standard-Ausgang weitergeleitet; die ersten zwei Kanäle bzw. Mono werden als Stereo ausgegeben. Kein Mitschnitt auf Festplatte. Zugewiesene Anwendungen werden direkt auf das jeweilige Gerät geroutet. Beim Wechsel auf ein normales Wiedergabegerät werden durch Sound Splitter geänderte App-Routen auf Windows-Standard gesetzt, nicht auf frühere individuelle Windows-App-Einstellungen. Inaktive Anwendungen werden beim nächsten erkannten Audiostart zurückgesetzt, solange Sound Splitter im Hintergrund läuft. Die in 0.2.0 gespeicherten Zuweisungen werden übernommen. Schließen und Updates nur bei ausgeschaltetem Cable-Modus. Wenn die Weiterleitung nicht startet, ein normales Windows-Wiedergabegerät wählen. Nicht getestet mit Hardware: Mehrkanal- und Exklusivwiedergabe, Latenz, lange Laufzeit und fehlertolerantes Routenumstellen. Kein eigener virtueller Treiber, keine Browser-Tab-Trennung.
