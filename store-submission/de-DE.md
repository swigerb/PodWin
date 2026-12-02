# de-DE

## Short description

```text
PodWin ist eine kostenlose Windows-11-App für Microsoft-WSLc-Container. Verwende eigene Sitzungen; durchsuche, filtere, sortiere und prüfe Container, Images und schreibgeschützte Inventare; prüfe Protokolle und führe zustimmungspflichtige lokale MCP Agent Sandboxes ohne Telemetrie aus.
```

## Description

```text
Anforderungen: PodWin läuft auf x64- und Arm64-PCs mit Windows 11 24H2 (Build 26100) oder höher. Auf Arm64-PCs läuft PodWin nativ, aber jeder WSLc-Vorgang bleibt nicht verfügbar, bis die Arm64-Unterstützung geprüft ist. Installiere Microsoft WSL 2.9.3 oder höher sowie Microsoft-WSLc-Client und -Runtime 3.0.3, 3.0.4 oder 3.0.5 separat. Auf x64-PCs mit einem Build nach 26300 können WSLc 3.0.3 und 3.0.4 weiterhin geprüfte schreibgeschützte Erkennung, Inventare, Details und Protokolle ohne eigene Sitzung bereitstellen. Eigene PodWin-Sitzungen, OCI-Imageabrufe, Agent Sandboxes, Netzwerklesevorgänge und alle WSLc-3.0.5-Lesevorgänge benötigen Windows 11 24H2, 25H2 oder 26H2 (Builds 26100, 26200 oder 26300), x64. Bei Builds 26100 und 26200 benötigen SDK-Routen für eigene Sitzungen, OCI-Imageabrufe und Agent Sandboxes die installierte WSLc-Runtime 3.0.5; installierte Runtimes 3.0.3 und 3.0.4 sind für diese SDK-Routen nur bei Build 26300 qualifiziert. CLI-Lesevorgänge sind vom installierten Runtime unabhängig.

PodWin ist eine kostenlose, native Windows-11-Desktop-App mit Fluent-2-Design für Microsoft-WSLc-Container.

START UND EIGENE SITZUNGEN
Beim Start prüft PodWin die WSLc-Voraussetzungen und bietet Einrichtungshilfe, wenn WSLc fehlt. Es erkennt vorhandene WSLc-Sitzungen und verbindet sich erst nach einer Bestätigung.

Mit Zustimmung kann PodWin eine eigene, dedizierte PodWin-WSLc-Sitzung erstellen, erneut verbinden, ihren Status prüfen und beenden.

CONTAINER UND IMAGES
Durchsuche, filtere und sortiere Container, prüfe Containerdetails und zeige begrenzte Protokolle mit Follow an, einschließlich WSLc 3.0.5. Öffne veröffentlichte Loopback-Ports im Standardbrowser.

Durchsuche das lokale OCI-Imageinventar und die Imagedetails. Übertrage ein OCI-Image nur nach ausdrücklicher Zustimmung in die eigene PodWin-Sitzung.

NETZWERKE UND VOLUMES
Liste und prüfe Netzwerke nur lesend in einer aktiven eigenen PodWin-Sitzung. Durchsuche schreibgeschützte Volumeinventare und -details; Werte werden standardmäßig geschwärzt. PodWin kann keine Volumes erstellen, entfernen oder zurückfordern.

AGENT SANDBOXES
Ein integrierter lokaler MCP-Server stellt vier Tools für lokale KI-Coding-Agents bereit. Agent Sandboxes verwenden private WSLc-Sitzungscontainer mit deaktivierter Netzwerkfunktion. Der MCP-Listener ist standardmäßig ausgeschaltet. Wähle Enable MCP for this launch; PodWin fragt dann "Enable agent MCP for this launch?" und verlangt "Enable for this launch"; die Aktivierung gilt nur für diesen Start. Jede Erstellungs-, Ausführungs- und Löschanfrage erfordert eine neue Zustimmung. PodWin behandelt eine Agentenanforderung niemals als Benutzereinwilligung und führt kein Hintergrund-Polling durch. Ein Sidecar unter einem anderen Windows-Konto oder mit anderer Berechtigungsstufe wird mit "PodWin refused this MCP sidecar." abgewiesen. Kill Switch beendet eine genaue Sandbox mit einem Klick und ohne Bestätigungsdialog. Die Isolation wurde nicht unabhängig qualifiziert; weder sichere Isolation noch zurückgewonnene Bytes werden behauptet.

OBERFLÄCHE UND DATENSCHUTZ
Ctrl+K öffnet die Command Palette von jedem Punkt im Hauptfenster. Verwende Ctrl+1–Ctrl+8 zur Seitennavigation; Ctrl+5 ist nicht belegt. Tastaturbedienung und Unterstützung für Bildschirmleseprogramme sind enthalten. Wähle Light, Dark oder Use Windows setting; die Oberfläche verwendet Fluent 2 und Mica. Aktiviere oder deaktiviere Start at sign-in unter Settings > Updates and startup.

PodWin sendet keine Telemetriedaten. Diagnosedaten bleiben lokal, geschwärzt und größenbegrenzt. Der Datenträger und Eigentumsdatensatz der eigenen Sitzung sowie Datenträger und Eigentumsdatensätze von Agent Sandboxes werden außerhalb des Pakets gespeichert. Daten eigener Sitzungen bleiben nach Sitzungsende, Deinstallation und Reset erhalten; Sandboxdaten bleiben nach Destroy, Deinstallation und Reset erhalten. PodWin löscht sie niemals, und WSLc-Registrierungen können bestehen bleiben. Die Entfernungsschritte stehen in der integrierten User Guide und auf der PodWin-Website.

HINWEISE UND KOMPATIBILITÄT
PodWin wird von Brian Swiger entwickelt und von MightyB veröffentlicht. Dies ist kein Docker-Client: PodWin erhebt keine Docker-API-, Kubernetes- oder Docker-Kompatibilitätsansprüche.

Microsoft Store verwaltet Updates.
```

## Feature bullets

```text
Prüfe WSLc-Voraussetzungen und vorhandene Sitzungen; verbinde dich nur nach ausdrücklicher Zustimmung
Erstelle, verbinde erneut, prüfe den Status und beende eine eigene PodWin-WSLc-Sitzung mit Zustimmung
Bewahre Datenträger und Eigentumsdatensätze eigener Sitzungen und Sandboxes nach Beendigung oder Destroy, Deinstallation und Reset
Filtere, sortiere und prüfe Container und Containerdetails
Zeige begrenzte Containerprotokolle mit Follow an, einschließlich WSLc 3.0.5
Öffne veröffentlichte Loopback-Ports im Standardbrowser
Durchsuche lokale OCI-Imageinventare und Details und übertrage anschließend mit Zustimmung
Liste und prüfe Netzwerke nur lesend in einer aktiven eigenen PodWin-Sitzung
Durchsuche schreibgeschützte Volumeinventare und -details mit standardmäßig geschwärzten Werten
Halte das Volumeinventar schreibgeschützt und unverändert
Stelle vier MCP-Tools für private Agent Sandboxes mit deaktiviertem Netzwerk bereit
Halte den MCP-Listener standardmäßig ausgeschaltet und verlange Zustimmung
Verlange neue Bestätigung für MCP create, execute und destroy; Agentenanforderungen erteilen nie Berechtigung
Navigiere mit Ctrl+K, Ctrl+1–Ctrl+8
Unterstütze Tastatur- und Bildschirmleseprogramme mit den Themen Light, Dark und Use Windows setting
Verwende Fluent 2 und Mica in einer Windows-UI
Sende keine Telemetriedaten und halte Diagnosedaten lokal, geschwärzt und größenbegrenzt
Öffne die integrierte User Guide
Finde Entfernungsschritte in der User Guide und auf der PodWin-Website
Verwende klare, auf WSLc ausgerichtete Abläufe für Sitzungen, Inventare und Container
```

## What's new

```text
PodWin 1.2.2 macht die Erstinstallation übersichtlicher. Eine Einrichtungskarte und ein Hilfeeintrag führen Sie durch die Verbindung mit WSLc. Sie können eine PodWin-Sitzung benennen und CPU- und Arbeitsspeicher-Ressourcen auswählen. Bei privatem Sitzungsspeicher kann PodWin den Zugriff nur nach Ihrer Zustimmung reparieren und einen leeren privaten Sitzungsordner entfernen. Auch die Wiederherstellung aufbewahrter Sitzungen nach einem Neustart wurde zuverlässiger; der Einrichtungsstatus zeigt Zustimmung klar und verständlich an. Beim Aktualisieren der Containerliste bleiben Bildlaufposition und Tastaturfokus erhalten, und die Symbolleiste bleibt bei 200 % Textgröße erreichbar. Agent Sandboxes enthält eine integrierte MCP-Einrichtungsanleitung mit Tastaturzugriff. Unter Einstellungen > Info finden Sie Links zum Microsoft Store und zum Support, die Paketversion des Store-Pakets und einen dauerhaft sichtbaren Einrichtungslink. Beibehalten werden außerdem das Fluent-2-Design aus 1.2.0, Verbesserungen der Barrierefreiheit, .NET 11, höhere Zuverlässigkeit für WSLc und native x64-/Arm64-Pakete.
```
