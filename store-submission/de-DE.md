# de-DE

## Short description

```text
Linux-Container unter Windows 11 ausführen und verwalten, ohne Befehle einzutippen. Rufen Sie Images ab, verfolgen Sie Protokolle, öffnen Sie Web-Apps im Browser oder geben Sie einem lokalen KI-Coding-Agenten eine Sandbox unter Ihrer Kontrolle. Kostenlos, nativ, ohne Telemetrie. Erfordert WSL.
```

## Description

```text
PodWin ist eine kostenlose, native Windows 11-App zum Ausführen und Verwalten von Linux-Containern mit WSLc, der Containerfunktion des Windows-Subsystems für Linux (WSL). WSL stammt von Microsoft und wird separat installiert.

Wählen Sie ein Image aus, führen Sie es aus, verfolgen Sie die Protokolle und öffnen Sie es im Browser, ohne einen Befehl einzutippen. PodWin zeigt Ihnen genau, was geschehen wird, und fragt nach, bevor etwas heruntergeladen, ausgeführt, geändert oder gelöscht wird.

SCHNELL STARTEN
• Ein geprüftes Starter-Image auswählen oder eine öffentliche Registry durchsuchen
• Einen Dienst wie NGINX oder PostgreSQL in einem Ablauf abrufen und ausführen
• Ausführungseinstellungen als Voreinstellung speichern

CONTAINER AUSFÜHREN UND VERWALTEN
• Mit Ports, Umgebungswerten, Ordnern, Volumes und einer Neustartrichtlinie ausführen
• Container starten, beenden, neu starten und löschen sowie ihre Webseiten im Browser öffnen
• Dateien zwischen Windows und einem Container kopieren
• Netzwerke und Volumes erstellen und Container mit einem Netzwerk verbinden
• Ein gespeichertes Image aus einer Archivdatei laden (.tar oder .tar.gz)
• Ein Image in einer Sandbox ohne Netzwerk testen

PROBLEME SCHNELLER FINDEN
• Sehen, welche Container einwandfrei laufen
• Containerprotokolle verfolgen, filtern, durchsuchen und speichern
• CPU- und Speichernutzung live sowie Sitzungsereignisse in Echtzeit beobachten
• Ports, Einbindungen und Netzwerke prüfen. Werte von Umgebungsvariablen bleiben verborgen, bis Sie sie anzeigen
• Sehen, wie viel Speicherplatz Ihre Sitzungen und Sandboxes belegen

SANDBOXES FÜR KI-CODING-AGENTEN
• GitHub Copilot, Visual Studio Code, Claude Desktop oder einen anderen Agenten über das Model Context Protocol (MCP) verbinden
• Jede Sandbox ist ein eigener Linux-Container mit deaktiviertem Netzwerk
• Sie genehmigen jede Sandbox und jeden Befehl. Eine Anforderung des Agenten gilt nie als Ihre Zustimmung
• Eine Sandbox mit einem Klick beenden, ohne weitere Rückfrage
• Der Agentenzugriff ist standardmäßig ausgeschaltet. Sie aktivieren ihn jeweils nur für einen Start

Die Isolation der Sandboxes wurde nicht unabhängig geprüft.

STANDARDMÄSSIG PRIVAT
PodWin benötigt kein Konto, sendet keine Telemetrie und liest Ihre Container nur, wenn Sie es verlangen, oder solange Sie die Live-Nutzung eingeschaltet lassen. Es schlägt Images nur dann in einer Registry nach, wenn Sie darum bitten und es zuvor erlaubt haben.

Die Diagnoseprotokolle bleiben auf Ihrem PC und enthalten niemals Containerausgaben.

FÜR WINDOWS 11 ENTWICKELT
Fluent-Design in Hell, Dunkel oder mit hohem Kontrast. Tastenkombinationen, eine Kommandopalette (Strg+K) und Unterstützung für Bildschirmleseprogramme. Verfügbar auf Englisch, Deutsch, Spanisch, Französisch und Japanisch.

GUT ZU WISSEN
• Die Datenträger Ihrer Sitzung und Ihrer Sandboxes bleiben auf Ihrem PC, wenn Sie PodWin deinstallieren oder zurücksetzen. Das integrierte Benutzerhandbuch (auf Englisch) und die PodWin-Website erklären, wie Sie sie entfernen.
• PodWin ist kein Docker-Client. Die Docker-API und Kubernetes werden nicht unterstützt.

SYSTEMANFORDERUNGEN
• Windows 11 24H2 (Build 26100) oder neuer, auf x64 oder Arm64
• WSL 3.0.5 oder neuer. Führen Sie dazu „wsl --update“ in einem Terminal aus. WSL 3.0.3 und 3.0.4 funktionieren mit Einschränkungen. Einige Funktionen erfordern WSL 3.1.0 oder neuer.

PodWin wird von Brian Swiger entwickelt und von MightyB veröffentlicht.
```

## Feature bullets

```text
Aus geprüften Starter-Images wählen oder eine öffentliche Registry durchsuchen
Einen Dienst in einem Ablauf abrufen und ausführen
Mit Ports, Umgebungswerten, Ordnern, Volumes und einer Neustartrichtlinie ausführen
Ausführungseinstellungen als Voreinstellungen speichern
Container starten, beenden, neu starten und löschen
Die Webseite eines Containers im Browser öffnen
Dateien zwischen Windows und einem Container kopieren
Sehen, welche Container einwandfrei laufen
Containerprotokolle verfolgen, filtern, durchsuchen und speichern
CPU- und Speichernutzung live beobachten
Sitzungsereignisse in Echtzeit beobachten
Netzwerke und Volumes erstellen
Ungenutzte Images, Volumes und Netzwerke entfernen
Sehen, wie viel Speicherplatz Sitzungen und Sandboxes belegen
Ein Image in einer Sandbox ohne Netzwerk testen
Einem lokalen KI-Coding-Agenten eine Sandbox geben und jeden Befehl genehmigen
Kein Konto und keine Telemetrie
Natives Windows 11-Design in Hell, Dunkel oder mit hohem Kontrast, lesbar bei 200 % Textgröße
Verfügbar auf Englisch, Deutsch, Spanisch, Französisch und Japanisch
Integriertes Benutzerhandbuch, auch offline (auf Englisch)
```

## What's new

```text
PodWin 2.0 erleichtert es, Container zu finden, auszuführen und zu verwalten.

• Beginnen Sie mit einer Liste sicherer Starter-Images oder suchen Sie in einer Registry. PodWin kontaktiert eine Registry erst, nachdem Sie dies erlaubt haben.
• Rufen Sie einen Dienst wie NGINX oder PostgreSQL ab und führen Sie ihn in einem Ablauf aus. Sie prüfen jeden Schritt.
• Führen Sie Container mit zusätzlichen Ports, Umgebungswerten, Ordnern, Volumes und einer Neustartrichtlinie aus und speichern Sie die Einstellungen als Voreinstellung.
• Richten Sie Ihre erste Sitzung mit einer einzigen Bestätigung ein. Wechseln Sie zwischen Sitzungen, ohne die Verbindung zuvor zu trennen.
• Erstellen Sie Netzwerke und Volumes und verbinden Sie Container mit einem Netzwerk.
• Laden Sie ein gespeichertes Image aus einer Archivdatei und testen Sie ein Image in einer Sandbox ohne Netzwerk, auf x64- und Arm64-PCs.
• Prüfen Sie den Health-Status eines Containers, kopieren Sie Dateien in Container hinein und aus ihnen heraus, beobachten Sie die CPU- und Speichernutzung live und filtern Sie Protokolle.
• Sehen Sie, wie viel Speicherplatz Sitzungen und Sandboxes belegen, und entfernen Sie die beibehaltenen Daten mehrerer Sandboxes auf einmal.
• Verbinden Sie GitHub Copilot, Visual Studio Code oder Claude Desktop mit einer vorgefertigten Konfiguration.
• Listen und Dialoge bleiben bei 200 % Textgröße lesbar.
```

## Previous release notes (1.6.0)

```text
PodWin 1.6.0 wird über den Microsoft Store als unterstützten öffentlichen Vertriebskanal bereitgestellt. Die Benutzeroberfläche ist jetzt auf Englisch, Deutsch, Spanisch, Französisch und Japanisch verfügbar, folgt der Windows-Anzeigesprache und verwendet für andere Sprachen Englisch. Ein Fehler beim Erstellen einer Agent-Sandbox wird jetzt zuverlässig auf der Seite Agent Sandboxes angezeigt. Beim Beenden von Logs Follow wartet PodWin kurz auf die neuesten Ausgaben, damit die letzten Zeilen weniger wahrscheinlich abgeschnitten werden. Zustimmungsdialoge ziehen den Fokus nach drei Sekunden nicht erneut auf Abbrechen, nachdem dieses Element erstmals den Fokus erhalten hat, und lenken ihn danach nicht von der Stelle ab, an der Sie oder eine Sprachausgabe ihn platziert haben. Die Bestätigungen für Beenden, Neustarten und Löschen von Containern sowie für Entfernen und Bereinigen von Images öffnen sich jetzt mit dem Tastaturfokus auf Abbrechen, der sicheren Standardauswahl. Bei einer unbekannten Prozessorarchitektur zeigt PodWin jetzt einen klaren, ehrlichen Status statt eines unsichtbaren Checklistenpunktes.
```
