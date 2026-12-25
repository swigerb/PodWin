# fr-FR

## Short description

```text
Exécutez et gérez des conteneurs Linux sous Windows 11 sans saisir de commandes. Extrayez des images, suivez les journaux, ouvrez des applications web dans le navigateur ou confiez à un agent de codage IA local un bac à sable que vous contrôlez. Gratuit, natif et sans télémétrie. Nécessite WSL.
```

## Description

```text
PodWin est une application gratuite et native pour Windows 11 qui permet d’exécuter et de gérer des conteneurs Linux avec WSLc, la fonctionnalité de conteneurs du Sous-système Windows pour Linux (WSL). WSL est fourni par Microsoft et s’installe séparément.

Choisissez une image, exécutez-la, suivez ses journaux et ouvrez-la dans votre navigateur sans saisir une seule commande. PodWin vous montre exactement ce qu’il va faire et demande votre accord avant de télécharger, d’exécuter, de modifier ou de supprimer quoi que ce soit.

DÉMARRER RAPIDEMENT
• Choisir une image de départ vérifiée ou rechercher dans un registre public
• Extraire et exécuter un service tel que NGINX ou PostgreSQL en un seul parcours
• Enregistrer les paramètres d’exécution sous forme de préréglage

EXÉCUTER ET GÉRER DES CONTENEURS
• Exécuter avec des ports, des valeurs d’environnement, des dossiers, des volumes et une stratégie de redémarrage
• Démarrer, arrêter, redémarrer et supprimer des conteneurs, et ouvrir leurs pages web dans le navigateur
• Copier des fichiers entre Windows et un conteneur
• Créer des réseaux et des volumes, et connecter des conteneurs à un réseau
• Charger une image enregistrée depuis une archive (.tar ou .tar.gz)
• Essayer une image dans un bac à sable sans réseau

TROUVER LES PROBLÈMES PLUS VITE
• Voir quels conteneurs fonctionnent correctement
• Suivre les journaux des conteneurs, les filtrer, y rechercher du texte et les enregistrer
• Suivre en temps réel l’utilisation du processeur et de la mémoire, ainsi que les événements de la session
• Vérifier les ports, les montages et les réseaux. Les valeurs des variables d’environnement restent masquées tant que vous ne les affichez pas
• Voir l’espace disque utilisé par vos sessions et vos bacs à sable

BACS À SABLE POUR AGENTS DE CODAGE IA
• Connecter GitHub Copilot, Visual Studio Code, Claude Desktop ou un autre agent avec le Model Context Protocol (MCP)
• Chaque bac à sable est un conteneur Linux distinct dont le réseau est désactivé
• Vous approuvez chaque bac à sable et chaque commande. La demande d’un agent ne vaut jamais consentement de votre part
• Arrêter un bac à sable en un clic, sans autre confirmation
• L’accès des agents est désactivé par défaut. Vous l’activez pour un seul lancement à la fois

L’isolement des bacs à sable n’a pas été vérifié de manière indépendante.

CONFIDENTIALITÉ PAR DÉFAUT
PodWin ne demande aucun compte, n’envoie aucune télémétrie et ne lit vos conteneurs que lorsque vous le demandez ou tant que vous gardez l’utilisation en temps réel activée. Il ne consulte un registre que si vous le demandez et l’autorisez.

Ses journaux de diagnostic restent sur votre PC et ne contiennent jamais la sortie des conteneurs.

CONÇU POUR WINDOWS 11
Design Fluent en mode clair, sombre ou à contraste élevé. Raccourcis clavier, palette de commandes (Ctrl+K) et prise en charge des lecteurs d’écran. Disponible en anglais, allemand, espagnol, français et japonais.

BON À SAVOIR
• Les disques de votre session et de vos bacs à sable restent sur votre PC si vous désinstallez ou réinitialisez PodWin. Le guide de l’utilisateur intégré (en anglais) et le site web de PodWin expliquent comment les supprimer.
• PodWin n’est pas un client Docker. Il ne prend en charge ni l’API Docker ni Kubernetes.

CONFIGURATION SYSTÈME REQUISE
• Windows 11 24H2 (build 26100) ou version ultérieure, sur x64 ou Arm64
• WSL 3.0.5 ou version ultérieure. Pour l’obtenir, exécutez « wsl --update » dans un terminal. WSL 3.0.3 et 3.0.4 fonctionnent avec des limitations. Certaines fonctionnalités nécessitent WSL 3.1.0 ou version ultérieure.

PodWin est développé par Brian Swiger et publié par MightyB.
```

## Feature bullets

```text
Choisir parmi des images de départ vérifiées ou rechercher dans un registre public
Extraire et exécuter un service en un seul parcours
Exécuter avec ports, valeurs d’environnement, dossiers, volumes et stratégie de redémarrage
Enregistrer les paramètres d’exécution sous forme de préréglages
Démarrer, arrêter, redémarrer et supprimer des conteneurs
Ouvrir la page web d’un conteneur dans le navigateur
Copier des fichiers entre Windows et un conteneur
Voir quels conteneurs fonctionnent correctement
Suivre les journaux des conteneurs, les filtrer, y rechercher du texte et les enregistrer
Suivre l’utilisation du processeur et de la mémoire en temps réel
Observer les événements de la session en temps réel
Créer des réseaux et des volumes
Supprimer les images, volumes et réseaux inutilisés
Voir l’espace disque utilisé par les sessions et les bacs à sable
Essayer une image dans un bac à sable sans réseau
Donner un bac à sable à un agent de codage IA local, et approuver chaque commande
Aucun compte et aucune télémétrie
Design natif Windows 11 en mode clair, sombre ou à contraste élevé, lisible avec un texte à 200 %
Disponible en anglais, allemand, espagnol, français et japonais
Guide de l’utilisateur intégré, utilisable hors connexion (en anglais)
```

## What's new

```text
PodWin 2.0 facilite la recherche, l’exécution et la gestion des conteneurs.

• Partez d’une liste d’images de départ sûres, ou recherchez dans un registre. PodWin ne contacte un registre qu’après votre autorisation.
• Extrayez et exécutez un service tel que NGINX ou PostgreSQL en un seul parcours. Vous vérifiez chaque étape.
• Exécutez des conteneurs avec davantage de ports, de valeurs d’environnement, de dossiers, de volumes et une stratégie de redémarrage, et enregistrez les paramètres sous forme de préréglage.
• Configurez votre première session en une seule confirmation. Passez d’une session à l’autre sans vous déconnecter d’abord.
• Créez des réseaux et des volumes, et connectez des conteneurs à un réseau.
• Chargez une image enregistrée depuis une archive, et essayez une image dans un bac à sable sans réseau, sur les PC x64 et Arm64.
• Consultez l’état de santé d’un conteneur, copiez des fichiers vers un conteneur et depuis un conteneur, suivez l’utilisation du processeur et de la mémoire en temps réel et filtrez les journaux.
• Consultez l’espace disque utilisé par les sessions et les bacs à sable, et supprimez en une seule fois les données conservées de plusieurs bacs à sable.
• Connectez GitHub Copilot, Visual Studio Code ou Claude Desktop avec une configuration prête à l’emploi.
• Les listes et les boîtes de dialogue restent lisibles avec une taille de texte de 200 %.
```

## Previous release notes (1.6.0)

```text
PodWin 1.6.0 est distribué via le Microsoft Store, le canal public pris en charge. L’interface est désormais disponible en anglais, allemand, espagnol, français et japonais, suit la langue d’affichage de Windows et utilise l’anglais pour les autres langues. L’échec de création d’une Agent Sandbox est désormais annoncé de façon fiable sur la page Agent Sandboxes. À l’arrêt de Logs Follow, PodWin attend brièvement les nouvelles sorties, ce qui réduit fortement les risques de couper les dernières lignes. Les dialogues de consentement cessent de déplacer le focus vers Annuler trois secondes après qu’Annuler a reçu le focus pour la première fois, afin de ne plus déplacer le focus depuis l’emplacement choisi par vous ou le lecteur d’écran. Les confirmations pour arrêter, redémarrer et supprimer des conteneurs, ainsi que pour supprimer et nettoyer des images, s’ouvrent désormais avec le focus clavier sur Annuler, le choix par défaut le plus sûr. Lorsqu'il ne reconnaît pas l’architecture du processeur, PodWin affiche désormais un état clair et honnête au lieu d’un élément invisible dans une liste de contrôle.
```
