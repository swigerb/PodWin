# de-DE

## Short description

```text
PodWin ist eine kostenlose Windows-11-App für Microsoft-WSLc-Container. Verwende eigene Sitzungen; durchsuche, filtere, sortiere und prüfe Container, Images und schreibgeschützte Inventare; prüfe Protokolle und führe zustimmungspflichtige lokale MCP Agent Sandboxes ohne Telemetrie aus.
```

## Description

```text
Anforderungen: PodWin benötigt den Microsoft-WSLc-Client 3.0.3 oder neuer und wurde mit WSLc 3.0.3, 3.0.4 und 3.0.5 getestet. Neuere WSLc-Versionen werden nicht blockiert. Nach einer erfolgreichen Ermittlung zeigt PodWin einen Informationshinweis, wenn der WSLc-Client neuer ist als getestet oder der Windows-Build neuer ist als die von PodWin geprüften Builds, und blockiert nie. Nur fehlende, fehlerhafte oder ältere als 3.0.3 WSLc-Client- oder Laufzeitversionen lehnt PodWin ab und zeigt den Grund an. PodWin läuft auf x64- und Arm64-PCs mit Windows 11 24H2 (Build 26100) oder neuer. Installieren Sie Microsoft WSL 2.9.3 oder neuer sowie den WSLc-Client und die installierte Laufzeit separat. Eigene Sitzungen, Image-Pull und Agent Sandboxes sind SDK-Owner-Routen und benötigen Windows 11 Build 26100 oder neuer sowie die installierte WSLc-Laufzeit 3.0.5 oder neuer bei Builds 26100 und 26200. Ab Build 26300 ist die installierte Laufzeit 3.0.3 oder neuer erforderlich. Das genaue SDK-Paket bleibt auf 3.0.3 festgelegt. Normale Containeraktionen verwenden dieselbe SDK-Owner-Route und behalten alle SDK-Beschränkungen sowie den WSLc-Client-Mindeststand 3.0.3 oder neuer bei. Auch das Streaming von Agent Sandboxes benötigt die installierte WSLc-Laufzeit 3.0.5 oder neuer bei jedem Build. CLI-Routen für Lesevorgänge sowie Image-, Netzwerk- und Volumenentfernung benötigen Windows 11 24H2 (Build 26100) oder neuer und den WSLc-Client 3.0.3 oder neuer.

PodWin ist eine kostenlose, native Windows-11-Desktop-App mit Fluent-2-Design für Microsoft-WSLc-Container.

START UND EIGENE SITZUNGEN
Beim Start prüft PodWin die WSLc-Voraussetzungen und bietet Einrichtungshilfe, wenn WSLc fehlt. Es erkennt vorhandene WSLc-Sitzungen und verbindet sich erst nach einer Bestätigung.

Mit Zustimmung kann PodWin eine eigene, dedizierte PodWin-WSLc-Sitzung erstellen, erneut verbinden, ihren Status prüfen und beenden.

CONTAINER UND IMAGES
Durchsuche, filtere und sortiere Container, prüfe Containerdetails und zeige begrenzte Protokolle mit Follow an, einschließlich WSLc 3.0.5. Öffne veröffentlichte Loopback-Ports im Standardbrowser.

Durchsuche das lokale OCI-Imageinventar und die Imagedetails. Übertrage ein OCI-Image nur nach ausdrücklicher Zustimmung in die eigene PodWin-Sitzung.

Starte auf der Seite „Images“ einen Container aus einem lokalen Image. Run öffnet ein Formular und fordert dich auf, die Eingaben zu prüfen und zu bestätigen, bevor etwas startet.

NETZWERKE UND VOLUMES
Liste und prüfe Netzwerke nur lesend in einer aktiven eigenen PodWin-Sitzung. Durchsuche Volumeinventare und -details und lösche ungenutzte Volumes; Werte werden standardmäßig geschwärzt. Volume Delete verwendet die CLI-Route und erfordert Windows 11 24H2 (Build 26100) oder höher sowie den WSLc-Client 3.0.3 oder höher. PodWin kann keine Volumes erstellen, verwendete Volumes entfernen, Volumes erzwungen entfernen, Volumes bereinigen oder VHDX- bzw. Datenträgerspeicherplatz zurückfordern.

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
Durchsuche lokale OCI-Imageinventare und Details, übertrage mit Zustimmung oder starte ein lokales Image nach Prüfung und Bestätigung
Liste und prüfe Netzwerke nur lesend in einer aktiven eigenen PodWin-Sitzung
Durchsuche Volumeinventare und -details und lösche ungenutzte Volumes mit Zustimmung
Biete keine Volume-Erstellung, kein Entfernen verwendeter Volumes, kein erzwungenes Entfernen, keine Bereinigung und keine Rückgewinnung an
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
PodWin 1.5.0 unterstützt native Arm64-PCs und zeigt einen Hinweis, wenn Windows neuer ist als die von PodWin geprüften Builds. Bei einer nicht verfügbaren WSLc-VM zeigt PodWin vor dem Wiederholen einen festen Hinweis. Sitzungsereignisse haben kurze lokalisierte Namen. Die Ergebniskarte für Images kann geschlossen werden und verschwindet nach einer Inventuraktualisierung. Zustimmung, Zulassungsliste und Testtext sind auf Deutsch, Spanisch, Französisch und Japanisch übersetzt. Diese Übersetzungen wurden offline maschinell rückübersetzt und von einem Agenten geprüft, nicht von Muttersprachlern. PodWin lehnt eine nicht qualifizierte eigene Sitzung ab und der Test nennt ehrliche Ablehnungsgründe. Wiederverbinden, Erstellen und Entfernen eines leeren Stamms erscheinen nur bei passendem beibehaltenem Sitzungszustand. Nach dem Löschen eines Containers zeigt die Fußzeile aktualisierte Container- und Image-Anzahlen; das Lebenszyklusmenü nennt deaktivierte Gründe nur, wenn alle Aktionen nicht verfügbar sind. Lösch- und Bereinigungszustimmungen nennen die Containerverwendung jedes Images als Satz, zum Beispiel Nicht verwendet (0 Container), statt als bloße Anzahl. Ein fehlgeschlagener Versuch zur Agent-Sandbox-Erstellung wird auf Agent-Sandboxes mit einer festen Meldung angekündigt. Auf der Seite Images kann Run jetzt Container aus einem lokalen Image starten. Run öffnet ein Formular und fordert dich auf, die Eingaben zu prüfen und zu bestätigen, bevor etwas startet.
```

## Previous release notes (1.4.1)

```text
PodWin 1.4.1 blockiert neuere WSLc-Versionen und neuere Windows-Builds nicht mehr. PodWin benötigt den WSLc-Client 3.0.3 oder höher und wurde mit WSLc 3.0.3 bis 3.0.5 getestet. Nach erfolgreicher Ermittlung zeigt PodWin einen Informationshinweis an, wenn der Client neuer als 3.0.5 ist oder der Windows-Build neuer ist als die von PodWin geprüften Builds. PodWin aus dem Microsoft Store erfordert Windows-11-Build 26100 oder höher und läuft auf x64- und Arm64-PCs. Die SDK-Beschränkung auf drei Builds gilt nicht für WSLc-Befehlszeilenfunktionen wie Listen von Containern, Images und Volumes, Protokolle sowie das Entfernen von Images und Volumes. Starten, Beenden, Neustarten und Löschen von Containern erfordern weiterhin den WSLc-Client 3.0.3 oder höher. Diese Aktionen, PodWin-eigene Sitzungen, Image-Pull und Agent Sandboxes erfordern außerdem alle folgenden Voraussetzungen: Windows-11-Build 26100 oder höher; das in PodWin integrierte WSLc-SDK in genau der Version 3.0.3; und eine installierte WSLc-Laufzeit ab Version 3.0.5 (Builds 26100 und 26200) oder ab Version 3.0.3 (spätere Builds). Alle anderen Bedingungen, einschließlich der Anforderungen an Zustimmung und Eigentum, gelten weiterhin.
```
