# Parallax Signature

Outil de fan **non officiel** pour Star Citizen, par Parallax Solutions.
Une touche en jeu : le programme lit la signature affichée par le scanner et
affiche par-dessus le jeu le minerai et le nombre de rochers.

## Ce qu'il fait, et ce qu'il ne fait pas

- Il regarde **uniquement la petite zone de l'écran que vous avez ciblée**, et
  **seulement quand vous appuyez sur la touche**.
- L'image est lue **en mémoire** puis effacée : **rien n'est enregistré sur le
  disque** (sauf si vous activez le mode diagnostic dans les paramètres).
- Il ne lit **ni la mémoire du jeu, ni le réseau**, et n'envoie aucune touche au jeu.
- Il télécharge les signatures des minerais depuis le site Parallax Solutions
  (données du jeu, Star Citizen Wiki) : elles suivent les patches automatiquement.
- Option : il lit le fichier `Game.log` (écrit par le jeu) pour vous prévenir
  quand un raffinage est terminé. Ce fichier n'est envoyé nulle part.

## Utilisation

1. Lancez `ParallaxSignature.exe` : une icône apparaît près de l'horloge Windows.
2. Mettez Star Citizen en mode **fenêtré sans bordure** (Borderless), sinon le
   bandeau ne peut pas s'afficher par-dessus le jeu.
3. En jeu, affichez une signature, puis appuyez sur **Ctrl + F9** : l'écran se
   fige, tracez un rectangle autour de l'icône de repère et du nombre (petite
   marge tout autour). C'est enregistré.
4. Ensuite, appuyez sur **F9** à chaque signature : le résultat s'affiche
   quelques secondes en haut de l'écran.

Clic droit sur l'icône : système où vous êtes (pour lever les rares doublons),
paramètres (touches, position du bandeau, alertes de raffinage), mise à jour
des signatures, quitter.

Le programme utilise le lecteur de texte intégré à Windows (Windows 10 version
2004 ou plus récent). S'il signale qu'il est indisponible, ajoutez la langue
« English (United States) » dans Paramètres Windows > Heure et langue.

## Fabriquer le programme (.exe)

### Le plus simple : la page « Releases »
Chaque version publiée est téléchargeable directement dans la page **Releases**
du dépôt (colonne de droite sur la page d'accueil du dépôt) : fichier
`ParallaxSignature-X.Y.Z.exe`.

### Option A : avec GitHub (rien à installer)
1. Créez un dépôt GitHub et envoyez-y ce dossier (le contenu, avec le dossier `.github`).
2. Onglet **Actions** : la construction se lance toute seule (2 à 3 minutes).
3. Ouvrez la dernière construction réussie, en bas : **Artifacts > ParallaxSignature**.
   Le fichier téléchargé contient `ParallaxSignature.exe`.

### Option B : sur votre PC
1. Installez le **SDK .NET 8** : https://dotnet.microsoft.com/download/dotnet/8.0
   (choisir « SDK », Windows x64).
2. Ouvrez un terminal (PowerShell) dans ce dossier, puis tapez :
   ```
   dotnet publish src/ParallaxSignature.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o out
   ```
3. Le programme est dans le dossier `out` : `ParallaxSignature.exe`.
   Il fonctionne seul, sans rien installer d'autre chez les membres.

### Avertissement Windows pendant les tests
Tant que le programme n'est pas publié sur le Microsoft Store, Windows affiche
« Windows a protégé votre ordinateur » : cliquez sur **Informations
complémentaires**, puis **Exécuter quand même**.

## Fichiers
Réglages : `%AppData%\ParallaxSignature\settings.json`
Signatures en cache : `%AppData%\ParallaxSignature\signatures.json`
Diagnostic (si activé) : `%AppData%\ParallaxSignature\diagnostic\`
