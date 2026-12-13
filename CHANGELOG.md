# Historique des versions

## 0.3.0

- **Collections intelligentes** : la recherche affichée s'enregistre sous un nom (texte, langage naturel ou non, précision) et se refait à chaque ouverture, avec les photos indexées depuis. Chaque base a ses collections (schéma v12).
- **Surveillance des dossiers** (désactivée par défaut) : les photos ajoutées ou modifiées dans les dossiers de la liste sont indexées automatiquement, quelques secondes après la fin de la copie ; jamais de suppression dans la base.

## 0.2.0

- **Plusieurs dossiers de photos** : liste de dossiers à indexer, chacun avec son option « sous-dossiers » ; dossier introuvable signalé et ignoré ; une photo présente dans deux dossiers n'est traitée qu'une fois.
- **Serveurs d'IA supplémentaires** sur le réseau local (Paramètres › Modèle d'IA) : l'indexation, l'analyse détaillée et les nouvelles descriptions se répartissent entre les serveurs, en parallèle. Bouton « Tester » pour chaque serveur.
- **Pause automatique** des tâches de fond pendant une recherche en langage naturel ou une question au chat, avec reprise automatique ; le bandeau l'indique.
- Depuis la 0.1 : recherche classique en temps réel sur une partie du nom de fichier ; analyse détaillée du contenu (inventaire des éléments visibles) ; tâches de fond qui ne s'arrêtent que sur Pause ou Arrêter ; réponse courte et structurée du modèle pour l'analyse.

## 0.1.0

Première version : indexation (métadonnées, description par un modèle d'IA local, couleur ou noir et blanc, catalogues Lightroom), fiche modifiable, chat, recherche par mots-clés et en langage naturel.
