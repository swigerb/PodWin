# fr-FR

## Short description

```text
PodWin est une application gratuite pour Windows 11 destinée aux conteneurs Microsoft WSLc. Utilisez des sessions dédiées; parcourez, filtrez, triez et inspectez les conteneurs, les images et les inventaires en lecture seule; examinez les journaux et exécutez des Agent Sandboxes MCP locaux soumis au consentement, avec zéro télémétrie.
```

## Description

```text
Configuration requise : PodWin nécessite le client Microsoft WSLc 3.0.3 ou ultérieur et a testé avec WSLc 3.0.3, 3.0.4 et 3.0.5. Les versions WSLc plus récentes fonctionnent. Après une découverte réussie, PodWin affiche l’avis informatif « WSLc est plus récent que les versions testées » et ne bloque jamais. Seules les versions de client ou de runtime WSLc absentes, mal formées ou antérieures à 3.0.3 sont refusées par PodWin, avec le motif affiché. PodWin fonctionne sur les PC x64 et Arm64 avec Windows 11 24H2 (build 26100) ou ultérieur, mais toutes les opérations WSLc restent indisponibles sur Arm64. Les restrictions liées à l’hôte, à l’architecture et aux canaux Direct et Store s’appliquent. Installez séparément Microsoft WSL 2.9.3 ou ultérieur, ainsi que le client WSLc et le runtime installé. Les sessions détenues, l’extraction d’images et les Agent Sandboxes sont des parcours SDK propriétaires qui nécessitent x64, les builds 26100, 26200 ou 26300 de Windows 11 et le runtime WSLc 3.0.5 ou ultérieur installé sur les builds 26100 et 26200. Sur le build 26300, le runtime installé 3.0.3 ou ultérieur est requis. Le package SDK exact reste fixé à 3.0.3. Les actions ordinaires sur les conteneurs utilisent le parcours SDK propriétaire et conservent toutes les restrictions SDK, ainsi que la limite du client WSLc 3.0.3 ou ultérieur. Le streaming des Agent Sandboxes nécessite aussi le runtime WSLc 3.0.5 ou ultérieur installé sur tous les builds. Les lectures via les parcours CLI et la suppression d’images, de réseaux et de volumes nécessitent x64, Windows 11 24H2 (build 26100) ou ultérieur et le client WSLc 3.0.3 ou ultérieur.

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
Ctrl+K ouvre la palette de commandes depuis n'importe quel emplacement de la fenêtre principale. Utilisez Ctrl+1–Ctrl+6 et Ctrl+, pour la navigation entre les pages. La navigation au clavier et la prise en charge des lecteurs d'écran sont incluses. Choisissez Light, Dark ou Use Windows setting; l'interface utilise Fluent 2 et Mica. Activez ou désactivez Start at sign-in dans Settings > Updates and startup.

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
Naviguer avec Ctrl+K, Ctrl+1–Ctrl+6 et Ctrl+,
Prendre en charge le clavier et les lecteurs d'écran avec les thèmes Light, Dark et Windows setting
Utiliser Fluent 2 et Mica dans une interface Windows
Ne pas envoyer de télémétrie et conserver les diagnostics locaux, expurgés et limités en taille
Ouvrir le User Guide intégré
Trouver les étapes de suppression dans le User Guide et sur le site web de PodWin
Utiliser des parcours clairs centrés sur WSLc pour les sessions, inventaires et conteneurs
```

## What's new

```text
PodWin 1.4.1 ne bloque plus les versions plus récentes de WSLc. Il nécessite le client WSLc 3.0.3 ou ultérieur et a été testé avec les versions 3.0.3 à 3.0.5 de WSLc. Après une détection réussie, PodWin vous informe si le client est plus récent que la version 3.0.5. PodWin du Microsoft Store nécessite le build 26100 de Windows 11 ou une version ultérieure. Les fonctionnalités WSLc exigent un PC x64 et le canal Direct ou Store. La restriction du SDK à trois builds ne concerne pas les fonctions en ligne de commande de WSLc telles que les listes de conteneurs, d'images et de volumes, les journaux et la suppression d'images et de volumes. Le démarrage, l'arrêt, le redémarrage et la suppression de conteneurs exigent toujours le client WSLc 3.0.3 ou ultérieur. Ces actions, les sessions détenues par PodWin, l'extraction d'images et les Agent Sandboxes exigent aussi tout ce qui suit : un PC x64 ; le canal Direct ou Store ; Windows 11 build 26100, 26200 ou 26300 ; le SDK WSLc intégré à PodWin, exactement en version 3.0.3 ; et le runtime WSLc installé 3.0.5 ou ultérieur (builds 26100 et 26200) ou 3.0.3 ou ultérieur (build 26300). Toutes les autres conditions, y compris les exigences de consentement et de propriété, restent en vigueur.
```

## Previous release notes (1.4.0)

```text
PodWin 1.4.0 clarifie les tâches courantes et gère mieux le texte agrandi. Supprimez ou nettoyez désormais des images, chacune après une confirmation précise. La fenêtre Utilisation des ressources espace les unités de mémoire, affiche les ID courts des conteneurs avec l'ID complet en info-bulle et ajoute Copier l'instantané. Si des prérequis manquent, PodWin n'affiche que Vérifier à nouveau, sans état vide redondant ; Lire l'utilisation des ressources reste masqué tant qu'une carte de configuration ou de prérequis s'affiche. La palette de commandes ajoute Actualiser l'inventaire et liste les conteneurs par nom, avec état, image et ID court. Le sélecteur de session explique l'échec de détection au lieu d'une liste vide. À 200 %, les volumes gardent Détails et Plus visibles et marquent Supprimer le volume comme destructif. Les confirmations d'images et de volumes sont mieux formulées. Agent Sandboxes affiche son titre et Actualiser au-dessus de l'état vide ; le consentement du bac à sable liste les hôtes autorisés en lignes lisibles. Les cartes d'environnement s'empilent en texte agrandi ; les détails de conteneur et les étiquettes réseau passent à la ligne sans être tronqués. Les boîtes de dialogue à seul bouton Fermer le gardent neutre, et celle d'échec de mise à jour affiche une icône d'erreur. Cette version corrige aussi les barres de titre de droite à gauche et améliore le focus clavier et la fiabilité.
```
