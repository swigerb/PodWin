# de-DE

## Short description

```text
Linux-Container unter Windows 11 ausführen und verwalten, ohne Befehle einzutippen. Rufen Sie Images ab, verfolgen Sie Protokolle, öffnen Sie Web-Apps im Browser oder geben Sie einem lokalen KI-Coding-Agenten eine Sandbox unter Ihrer Kontrolle. Kostenlos, nativ, ohne Telemetrie. Erfordert WSL.
```

## Description

```text
PodWin ist eine kostenlose, native Windows 11-App zum Ausführen und Verwalten von Linux-Containern mit WSLc, der Containerfunktion des Windows-Subsystems für Linux (WSL). WSL stammt von Microsoft und wird separat installiert.

Rufen Sie ein Image ab, führen Sie es aus, verfolgen Sie die Protokolle und öffnen Sie es im Browser, ohne einen Befehl einzutippen. PodWin zeigt Ihnen genau, was geschehen wird, und fragt nach, bevor etwas heruntergeladen, ausgeführt, geändert oder gelöscht wird.

CONTAINER AUSFÜHREN UND VERWALTEN
• Öffentliche Images abrufen und mit eigenem Namen, Argumenten und einem lokalen Port ausführen
• Container starten, beenden, neu starten und löschen
• Nach Ihrer Prüfung eine Datei oder einen Ordner in einen Container hinein- oder aus ihm herauskopieren
• Die Webseite eines Containers im Browser öffnen
• Ein Image in einer Sandbox ohne Netzwerk testen (nur unterstützte x64-PCs)
• Nicht mehr benötigte Images, Volumes und Netzwerke entfernen

PROBLEME SCHNELLER FINDEN
• Containerprotokolle verfolgen, durchsuchen und speichern
• Sehen, ob ein Container mit Integritätsprüfung fehlerfrei, fehlerhaft oder gerade im Start ist
• Eine Momentaufnahme der CPU- und Speichernutzung anzeigen
• Sitzungsereignisse in Echtzeit beobachten
• Ports, Einbindungen und Netzwerke prüfen. Werte von Umgebungsvariablen bleiben verborgen, bis Sie sie anzeigen

SANDBOXES FÜR KI-CODING-AGENTEN
• Einen lokalen Coding-Agenten über das Model Context Protocol (MCP) verbinden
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
• WSL 3.0.5 oder neuer. Führen Sie dazu „wsl --update“ in einem Terminal aus. WSL 3.0.3 und 3.0.4 funktionieren mit Einschränkungen.

PodWin wird von Brian Swiger entwickelt und von MightyB veröffentlicht.
```

## Feature bullets

```text
Öffentliche Container-Images abrufen
Ein Image mit eigenem Namen, Argumenten und einem lokalen Port ausführen
Container starten, beenden, neu starten, löschen und Dateien hinein- oder herauskopieren
Die Webseite eines Containers im Browser öffnen
Containerprotokolle verfolgen, durchsuchen und speichern
Momentaufnahme der CPU- und Speichernutzung anzeigen
Sitzungsereignisse in Echtzeit beobachten
Integrität, Ports, Einbindungen und Netzwerke von Containern prüfen
Werte von Umgebungsvariablen bleiben verborgen, bis Sie sie anzeigen
Ungenutzte Images, Volumes und Netzwerke entfernen
Ein Image in einer Sandbox ohne Netzwerk testen (unterstützte x64-PCs)
Einem lokalen KI-Coding-Agenten über MCP eine Sandbox geben
Jede Agent-Sandbox und jeden Befehl selbst genehmigen
Eine Agent-Sandbox mit einem Klick beenden
Die genaue Änderung prüfen, bevor Sie sie bestätigen
Kein Konto und keine Telemetrie
Natives Windows 11-Design in Hell, Dunkel oder mit hohem Kontrast
Tastenkombinationen und eine Kommandopalette (Strg+K)
Verfügbar auf Englisch, Deutsch, Spanisch, Französisch und Japanisch
Integriertes Benutzerhandbuch, auch offline (auf Englisch)
```

## What's new

```text
PodWin 1.6.0 wird über den Microsoft Store als unterstützten öffentlichen Vertriebskanal bereitgestellt. Die Benutzeroberfläche ist jetzt auf Englisch, Deutsch, Spanisch, Französisch und Japanisch verfügbar, folgt der Windows-Anzeigesprache und verwendet für andere Sprachen Englisch. Ein Fehler beim Erstellen einer Agent-Sandbox wird jetzt zuverlässig auf der Seite Agent Sandboxes angezeigt. Beim Beenden von Logs Follow wartet PodWin kurz auf die neuesten Ausgaben, damit die letzten Zeilen weniger wahrscheinlich abgeschnitten werden. Zustimmungsdialoge ziehen den Fokus nach drei Sekunden nicht erneut auf Abbrechen, nachdem dieses Element erstmals den Fokus erhalten hat, und lenken ihn danach nicht von der Stelle ab, an der Sie oder eine Sprachausgabe ihn platziert haben. Die Bestätigungen für Beenden, Neustarten und Löschen von Containern sowie für Entfernen und Bereinigen von Images öffnen sich jetzt mit dem Tastaturfokus auf Abbrechen, der sicheren Standardauswahl. Bei einer unbekannten Prozessorarchitektur zeigt PodWin jetzt einen klaren, ehrlichen Status statt eines unsichtbaren Checklistenpunktes.
```

## Previous release notes (1.4.1)

```text
PodWin 1.4.1 blockiert neuere WSLc-Versionen und neuere Windows-Builds nicht mehr. PodWin benötigt den WSLc-Client 3.0.3 oder höher und wurde mit WSLc 3.0.3 bis 3.0.5 getestet. Nach erfolgreicher Ermittlung zeigt PodWin einen Informationshinweis an, wenn der Client neuer als 3.0.5 ist oder der Windows-Build neuer ist als die von PodWin geprüften Builds. PodWin aus dem Microsoft Store erfordert Windows-11-Build 26100 oder höher und läuft auf x64- und Arm64-PCs. Die SDK-Beschränkung auf drei Builds gilt nicht für WSLc-Befehlszeilenfunktionen wie Listen von Containern, Images und Volumes, Protokolle sowie das Entfernen von Images und Volumes. Starten, Beenden, Neustarten und Löschen von Containern erfordern weiterhin den WSLc-Client 3.0.3 oder höher. Diese Aktionen, PodWin-eigene Sitzungen, Image-Pull und Agent Sandboxes erfordern außerdem alle folgenden Voraussetzungen: Windows-11-Build 26100 oder höher; das in PodWin integrierte WSLc-SDK in genau der Version 3.0.3; und eine installierte WSLc-Laufzeit ab Version 3.0.5 (Builds 26100 und 26200) oder ab Version 3.0.3 (spätere Builds). Alle anderen Bedingungen, einschließlich der Anforderungen an Zustimmung und Eigentum, gelten weiterhin.
```
