# fr-FR

## Short description

```text
PodWin est une application gratuite pour Windows 11 destinée aux conteneurs Microsoft WSLc. Utilisez des sessions dédiées; parcourez, filtrez, triez et inspectez les conteneurs, les images et les inventaires en lecture seule; examinez les journaux et exécutez des Agent Sandboxes MCP locaux soumis au consentement, avec zéro télémétrie.
```

## Description

```text
Configuration requise : PodWin fonctionne sur les PC x64 et Arm64 avec Windows 11 24H2 (build 26100) ou ultérieur. Sur les PC Arm64, PodWin fonctionne nativement, mais toutes les opérations WSLc restent indisponibles jusqu'à vérification de la prise en charge Arm64. Installez séparément Microsoft WSL 2.9.3 ou ultérieur ainsi que le client et le runtime Microsoft WSLc 3.0.3, 3.0.4 ou 3.0.5. Sur les PC x64 dont le build est ultérieur à 26300, WSLc 3.0.3 et 3.0.4 peuvent toujours fournir la découverte, les inventaires, les détails et les journaux en lecture seule vérifiés sans session détenue. Les sessions détenues par PodWin, l'extraction d'images, les Agent Sandboxes, les lectures réseau et toutes les lectures WSLc 3.0.5 nécessitent Windows 11 24H2, 25H2 ou 26H2 (builds 26100, 26200 ou 26300), x64. Sur les builds 26100 et 26200, les parcours SDK pour les sessions détenues, l'extraction d'images et les Agent Sandboxes nécessitent le runtime WSLc 3.0.5 installé; les runtimes 3.0.3 et 3.0.4 installés restent qualifiés pour ces parcours SDK uniquement sur le build 26300. Les lectures CLI restent indépendantes du runtime installé.

PodWin est une application gratuite et native pour Windows 11 avec une conception Fluent 2 destinée aux conteneurs Microsoft WSLc.

DÉMARRAGE ET SESSIONS DÉTENUES
Au démarrage, PodWin vérifie les prérequis WSLc et fournit des conseils de configuration si WSLc est absent. Il découvre les sessions WSLc existantes et ne s'y connecte qu'après confirmation.

Avec consentement, PodWin peut créer, reconnecter, vérifier l'état de et terminer une session WSLc dédiée détenue par PodWin.

CONTENEURS ET IMAGES
Parcourez, filtrez et triez les conteneurs, inspectez les détails des conteneurs et consultez des journaux limités avec Follow, y compris WSLc 3.0.5. Ouvrez les ports loopback publiés dans le navigateur par défaut.

Parcourez l'inventaire local des images OCI et leurs détails. Extrayez une image dans la session détenue par PodWin uniquement après consentement explicite.

RÉSEAUX ET VOLUMES
Listez et inspectez les réseaux en lecture seule dans une session détenue par PodWin en cours d'exécution. Parcourez les inventaires et détails des volumes en lecture seule, avec des valeurs expurgées par défaut. PodWin ne peut pas créer, supprimer ou récupérer des volumes.

AGENT SANDBOXES
Un serveur MCP local intégré expose quatre outils pour les agents locaux de programmation assistée par IA. Les Agent Sandboxes utilisent des conteneurs privés de session WSLc dont le réseau est désactivé. L'écouteur MCP est désactivé par défaut. Sélectionnez Enable MCP for this launch; PodWin demande alors "Enable agent MCP for this launch?" et exige "Enable for this launch"; l'activation ne s'applique qu'à cette exécution. Chaque demande de création, d'exécution ou de destruction nécessite une nouvelle confirmation. PodWin ne traite jamais une demande d'agent comme le consentement de l'utilisateur et n'effectue aucune interrogation en arrière-plan. Un sidecar exécuté sous un autre compte Windows ou avec une autre élévation est refusé avec "PodWin refused this MCP sidecar." Kill Switch arrête une sandbox précise d'un clic, sans boîte de dialogue de confirmation. L'isolation n'a pas fait l'objet d'une qualification indépendante; aucune isolation sécurisée ni aucun octet récupéré n'est revendiqué.

INTERFACE ET CONFIDENTIALITÉ
Ctrl+K ouvre la palette de commandes depuis n'importe quel emplacement de la fenêtre principale. Utilisez Ctrl+1–Ctrl+8 pour la navigation entre les pages; Ctrl+5 n'est pas assignée. La navigation au clavier et la prise en charge des lecteurs d'écran sont incluses. Choisissez Light, Dark ou Use Windows setting; l'interface utilise Fluent 2 et Mica. Activez ou désactivez Start at sign-in dans Settings > Updates and startup.

PodWin n'envoie aucune télémétrie. Les diagnostics restent locaux, expurgés et limités en taille. Le disque et l'enregistrement de propriété de la session détenue, ainsi que les disques et enregistrements de propriété des Agent Sandboxes, sont conservés hors du paquet. Les données de session détenue survivent à l'arrêt de la session, à la désinstallation et à Reset; les données de sandbox survivent à Destroy, à la désinstallation et à Reset. PodWin ne les supprime jamais, et les inscriptions WSLc peuvent rester. Les étapes de suppression figurent dans le User Guide intégré et sur le site web de PodWin.

À PROPOS ET COMPATIBILITÉ
PodWin est développé par Brian Swiger et publié par MightyB. Il ne s'agit pas d'un client Docker : PodWin ne revendique aucune compatibilité Docker API, Kubernetes ni Docker.

Microsoft Store gère les mises à jour.
```

## Feature bullets

```text
Découvrir les prérequis et les sessions WSLc existantes; se connecter uniquement après confirmation explicite
Créer, reconnecter, vérifier l'état et terminer avec consentement une session WSLc dédiée détenue par PodWin
Conserver les disques et enregistrements de propriété des sessions détenues et des sandboxes après arrêt ou Destroy, désinstallation et Reset
Filtrer, trier et inspecter les conteneurs et leurs détails
Afficher les journaux de conteneurs limités avec Follow, y compris WSLc 3.0.5
Ouvrir les ports loopback publiés dans le navigateur par défaut
Parcourir les inventaires et détails locaux des images OCI, puis les extraire avec consentement
Lister et inspecter les réseaux en lecture seule dans une session détenue par PodWin en cours d'exécution
Parcourir les inventaires et détails des volumes en lecture seule avec des valeurs expurgées par défaut
Conserver l'inventaire des volumes en lecture seule et intact
Exposer quatre outils MCP pour des Agent Sandboxes privés dont le réseau est désactivé
Maintenir l'écouteur MCP désactivé par défaut et exiger le consentement
Exiger une nouvelle confirmation pour les actions MCP create, execute et destroy; les demandes d'agents n'accordent jamais la permission
Naviguer avec Ctrl+K, Ctrl+1–Ctrl+8
Prendre en charge le clavier et les lecteurs d'écran avec les thèmes Light, Dark et Windows setting
Utiliser Fluent 2 et Mica dans une interface Windows
Ne pas envoyer de télémétrie et conserver les diagnostics locaux, expurgés et limités en taille
Ouvrir le User Guide intégré
Trouver les étapes de suppression dans le User Guide et sur le site web de PodWin
Utiliser des parcours clairs centrés sur WSLc pour les sessions, inventaires et conteneurs
```

## What's new

```text
PodWin 1.2.2 simplifie la configuration initiale. Une carte de configuration et une entrée d’aide vous guident dans la connexion à WSLc. Vous pouvez nommer une session PodWin et choisir ses ressources CPU et mémoire. Avec votre consentement, PodWin peut réparer l’accès au stockage privé des sessions et supprimer une racine privée de session vide. Il récupère aussi de manière plus fiable les sessions conservées après un redémarrage et indique clairement l’état du consentement initial. L’actualisation des conteneurs conserve la position de défilement et le focus clavier, et la barre d’outils reste accessible avec un texte à 200 %. Agent Sandboxes inclut un guide intégré de configuration MCP avec accès clavier. Settings > About propose des liens vers le Microsoft Store et l’assistance, affiche la version du package Store et conserve le lien de configuration visible lorsque la section est développée. Cette mise à jour inclut aussi le rafraîchissement Fluent 2, les améliorations d’accessibilité, .NET 11, les travaux de fiabilité WSLc et les packages natifs x64 et Arm64 introduits dans la version 1.2.0.
```
