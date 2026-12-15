# de-DE

## Short description

```text
PodWin ist eine kostenlose Windows-11-App für Microsoft-WSLc-Container. Verwende eigene Sitzungen; durchsuche, filtere, sortiere und prüfe Container, Images und schreibgeschützte Inventare; prüfe Protokolle und führe zustimmungspflichtige lokale MCP Agent Sandboxes ohne Telemetrie aus.
```

## Description

```text
Anforderungen: PodWin benötigt den Microsoft-WSLc-Client 3.0.3 oder neuer und wurde mit WSLc 3.0.3, 3.0.4 und 3.0.5 getestet. Neuere WSLc-Versionen funktionieren. Nach einer erfolgreichen Ermittlung zeigt PodWin den Informationshinweis „WSLc ist neuer als getestet“ und blockiert nie. Nur fehlende, fehlerhafte oder ältere als 3.0.3 WSLc-Client- oder Laufzeitversionen lehnt PodWin ab und zeigt den Grund an. PodWin läuft auf x64- und Arm64-PCs mit Windows 11 24H2 (Build 26100) oder neuer, aber jeder WSLc-Vorgang bleibt auf Arm64 nicht verfügbar. Die Beschränkungen für Direct und Store gelten. Installieren Sie Microsoft WSL 2.9.3 oder neuer sowie den WSLc-Client und die installierte Laufzeit separat. Eigene Sitzungen, Image-Pull und Agent Sandboxes sind SDK-Owner-Routen und benötigen x64, Windows 11 Build 26100, 26200 oder 26300 sowie die installierte WSLc-Laufzeit 3.0.5 oder neuer bei Builds 26100 und 26200. Bei Build 26300 ist die installierte Laufzeit 3.0.3 oder neuer erforderlich. Das genaue SDK-Paket bleibt auf 3.0.3 festgelegt. Normale Containeraktionen verwenden dieselbe SDK-Owner-Route und behalten alle SDK-Beschränkungen sowie den WSLc-Client-Mindeststand 3.0.3 oder neuer bei. Auch das Streaming von Agent Sandboxes benötigt die installierte WSLc-Laufzeit 3.0.5 oder neuer bei jedem Build. CLI-Routen für Lesevorgänge sowie Image-, Netzwerk- und Volumenentfernung benötigen x64, Windows 11 24H2 (Build 26100) oder neuer und den WSLc-Client 3.0.3 oder neuer.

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
Ctrl+K öffnet die Command Palette von jedem Punkt im Hauptfenster. Verwende Ctrl+1–Ctrl+6 und Ctrl+, zur Seitennavigation; Tastaturbedienung und Unterstützung für Bildschirmleseprogramme sind enthalten. Wähle Light, Dark oder Use Windows setting; die Oberfläche verwendet Fluent 2 und Mica. Aktiviere oder deaktiviere Start at sign-in unter Settings > Updates and startup.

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
Navigiere mit Ctrl+K, Ctrl+1–Ctrl+6 und Ctrl+,
Unterstütze Tastatur- und Bildschirmleseprogramme mit den Themen Light, Dark und Use Windows setting
Verwende Fluent 2 und Mica in einer Windows-UI
Sende keine Telemetriedaten und halte Diagnosedaten lokal, geschwärzt und größenbegrenzt
Öffne die integrierte User Guide
Finde Entfernungsschritte in der User Guide und auf der PodWin-Website
Verwende klare, auf WSLc ausgerichtete Abläufe für Sitzungen, Inventare und Container
```

## What's new

```text
PodWin 1.4.1 blockiert neuere WSLc-Versionen nicht mehr. PodWin benötigt den WSLc-Client 3.0.3 oder höher und wurde mit WSLc 3.0.3 bis 3.0.5 getestet. Nach erfolgreicher Ermittlung zeigt PodWin einen Informationshinweis an, wenn der Client neuer als 3.0.5 ist. PodWin aus dem Microsoft Store erfordert Windows-11-Build 26100 oder höher. WSLc-Funktionen erfordern einen x64-PC und den Direct- oder Store-Kanal. Die SDK-Beschränkung auf drei Builds gilt nicht für WSLc-Befehlszeilenfunktionen wie Listen von Containern, Images und Volumes, Protokolle sowie das Entfernen von Images und Volumes. Starten, Beenden, Neustarten und Löschen von Containern erfordern weiterhin den WSLc-Client 3.0.3 oder höher. Diese Aktionen, PodWin-eigene Sitzungen, Image-Pull und Agent Sandboxes erfordern außerdem alle folgenden Voraussetzungen: einen x64-PC; den Direct- oder Store-Kanal; Windows-11-Build 26100, 26200 oder 26300; das in PodWin integrierte WSLc-SDK in genau der Version 3.0.3; und eine installierte WSLc-Laufzeit ab Version 3.0.5 (Builds 26100 und 26200) oder ab Version 3.0.3 (Build 26300). Alle anderen Bedingungen, einschließlich der Anforderungen an Zustimmung und Eigentum, gelten weiterhin.
```

## Previous release notes (1.4.0)

```text
PodWin 1.4.0 macht alltägliche Aufgaben klarer und funktioniert besser bei großer Schrift. Entferne oder bereinige jetzt Images, jeweils nach einer gezielten Bestätigung. Der Dialog „Ressourcenverbrauch“ setzt Abstände vor Speichereinheiten, zeigt kurze Container-IDs mit vollständiger ID im Tooltip und bietet „Momentaufnahme kopieren“. Fehlen Voraussetzungen, zeigt PodWin nur eine Aktion „Nochmals prüfen“ ohne redundanten Leerzustand; „Ressourcenverbrauch lesen“ bleibt ausgeblendet, solange eine Einrichtungs- oder Voraussetzungskarte angezeigt wird. Die Befehlspalette bietet „Inventar aktualisieren“ und listet Container nach Name mit Status, Image und kurzer ID. Die Sitzungsauswahl erklärt Erkennungsfehler statt einer leeren Liste. Volumes behalten bei 200 % Text „Details“ und „Mehr“ sichtbar und kennzeichnen „Volume löschen“ als destruktiv; die Bestätigungen für Images und Volumes sind klarer formuliert. Agent Sandboxes zeigt Überschrift und „Aktualisieren“ über dem Leerzustand, die Sandbox-Zustimmung listet erlaubte Hosts in lesbaren Zeilen. Umgebungskarten stapeln sich bei großer Schrift; Containerdetails und Netzwerkbeschriftungen werden umbrochen statt abgeschnitten. Nur-Schließen-Dialoge behalten eine neutrale Schaltfläche „Schließen“, und der Dialog für Updatefehler zeigt ein Fehlersymbol. Dieses Update verbessert außerdem Rechts-nach-links-Titelzeilen, den Tastaturfokus und die Zuverlässigkeit.
```
