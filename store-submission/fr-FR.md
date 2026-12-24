# fr-FR

## Short description

```text
Exécutez et gérez des conteneurs Linux sous Windows 11 sans saisir de commandes. Extrayez des images, suivez les journaux, ouvrez des applications web dans le navigateur ou confiez à un agent de codage IA local un bac à sable que vous contrôlez. Gratuit, natif et sans télémétrie. Nécessite WSL.
```

## Description

```text
PodWin est une application gratuite et native pour Windows 11 qui permet d’exécuter et de gérer des conteneurs Linux avec WSLc, la fonctionnalité de conteneurs du Sous-système Windows pour Linux (WSL). WSL est fourni par Microsoft et s’installe séparément.

Extrayez une image, exécutez-la, suivez ses journaux et ouvrez-la dans votre navigateur sans saisir une seule commande. PodWin vous montre exactement ce qu’il va faire et demande votre accord avant de télécharger, d’exécuter, de modifier ou de supprimer quoi que ce soit.

EXÉCUTER ET GÉRER DES CONTENEURS
• Extraire des images publiques et les exécuter avec un nom, des arguments et un port local
• Démarrer, arrêter, redémarrer et supprimer des conteneurs
• Copier un fichier ou un dossier vers un conteneur ou depuis un conteneur, après examen de la copie
• Ouvrir la page web d’un conteneur dans le navigateur
• Essayer une image dans un bac à sable sans réseau (PC x64 pris en charge uniquement)
• Supprimer les images, les volumes et les réseaux devenus inutiles

TROUVER LES PROBLÈMES PLUS VITE
• Suivre les journaux des conteneurs, y rechercher du texte et les enregistrer
• Voir si un conteneur doté d’une vérification de santé est sain, défectueux ou en cours de démarrage
• Afficher un instantané de l’utilisation du processeur et de la mémoire
• Observer les événements de la session en temps réel
• Vérifier les ports, les montages et les réseaux. Les valeurs des variables d’environnement restent masquées tant que vous ne les affichez pas

BACS À SABLE POUR AGENTS DE CODAGE IA
• Connecter un agent de codage local avec le Model Context Protocol (MCP)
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
• WSL 3.0.5 ou version ultérieure. Pour l’obtenir, exécutez « wsl --update » dans un terminal. WSL 3.0.3 et 3.0.4 fonctionnent avec des limitations.

PodWin est développé par Brian Swiger et publié par MightyB.
```

## Feature bullets

```text
Extraire des images de conteneurs publiques
Exécuter une image avec un nom, des arguments et un port local
Démarrer, arrêter, redémarrer et supprimer des conteneurs ; copier des fichiers dans les deux sens
Ouvrir la page web d’un conteneur dans le navigateur
Suivre les journaux des conteneurs, y rechercher du texte et les enregistrer
Afficher un instantané de l’utilisation du processeur et de la mémoire
Observer les événements de la session en temps réel
Vérifier la santé, les ports, les montages et les réseaux
Les valeurs des variables d’environnement restent masquées tant que vous ne les affichez pas
Supprimer les images, volumes et réseaux inutilisés
Essayer une image dans un bac à sable sans réseau (PC x64 pris en charge)
Donner un bac à sable à un agent de codage IA local avec MCP
Approuver vous-même chaque bac à sable et chaque commande d’un agent
Arrêter le bac à sable d’un agent en un clic
Vérifier la modification exacte avant de la confirmer
Aucun compte et aucune télémétrie
Design natif de Windows 11 en mode clair, sombre ou à contraste élevé
Raccourcis clavier et palette de commandes (Ctrl+K)
Disponible en anglais, allemand, espagnol, français et japonais
Guide de l’utilisateur intégré, utilisable hors connexion (en anglais)
```

## What's new

```text
PodWin 1.6.0 est distribué via le Microsoft Store, le canal public pris en charge. L’interface est désormais disponible en anglais, allemand, espagnol, français et japonais, suit la langue d’affichage de Windows et utilise l’anglais pour les autres langues. L’échec de création d’une Agent Sandbox est désormais annoncé de façon fiable sur la page Agent Sandboxes. À l’arrêt de Logs Follow, PodWin attend brièvement les nouvelles sorties, ce qui réduit fortement les risques de couper les dernières lignes. Les dialogues de consentement cessent de déplacer le focus vers Annuler trois secondes après qu’Annuler a reçu le focus pour la première fois, afin de ne plus déplacer le focus depuis l’emplacement choisi par vous ou le lecteur d’écran. Les confirmations pour arrêter, redémarrer et supprimer des conteneurs, ainsi que pour supprimer et nettoyer des images, s’ouvrent désormais avec le focus clavier sur Annuler, le choix par défaut le plus sûr. Lorsqu'il ne reconnaît pas l’architecture du processeur, PodWin affiche désormais un état clair et honnête au lieu d’un élément invisible dans une liste de contrôle.
```

## Previous release notes (1.4.1)

```text
PodWin 1.4.1 ne bloque plus les versions plus récentes de WSLc ni les builds Windows plus récents. Il nécessite le client WSLc 3.0.3 ou ultérieur et a été testé avec les versions 3.0.3 à 3.0.5 de WSLc. Après une détection réussie, PodWin vous informe si le client est plus récent que la version 3.0.5 ou si le build Windows est plus récent que ceux examinés par PodWin. PodWin du Microsoft Store nécessite le build 26100 de Windows 11 ou une version ultérieure et fonctionne sur les PC x64 et Arm64. La restriction du SDK à trois builds ne concerne pas les fonctions en ligne de commande de WSLc telles que les listes de conteneurs, d'images et de volumes, les journaux et la suppression d'images et de volumes. Le démarrage, l'arrêt, le redémarrage et la suppression de conteneurs exigent toujours le client WSLc 3.0.3 ou ultérieur. Ces actions, les sessions détenues par PodWin, l'extraction d'images et les Agent Sandboxes exigent aussi tout ce qui suit : Windows 11 build 26100 ou ultérieur ; le SDK WSLc intégré à PodWin, exactement en version 3.0.3 ; et le runtime WSLc installé 3.0.5 ou ultérieur (builds 26100 et 26200) ou 3.0.3 ou ultérieur (builds suivants). Toutes les autres conditions, y compris les exigences de consentement et de propriété, restent en vigueur.
```
