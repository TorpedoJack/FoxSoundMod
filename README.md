# Fox Sound Mod

A client mod for SPT 5.0 that replaces the game's sounds with your own. Drop WAV files into a folder and restart the game.

- **Weapons:** gunshots for indoor and outdoor, near and distant, and suppressed fire, plus reload and handling sounds.
  Guns that share sounds in the base game can each have their own.
- **Everything else:** grenades, shell casings, aiming, gear movement, items, menus and menu music.
- **Variations:** add several files for one sound and the game switches between them.

Anything you do not replace keeps its original sound. The one built-in change is that splints use the bandage sounds in the inventory.

**No sounds are included.** [assets/README.txt](assets/README.txt) explains the folders, file names and audio format,
[assets/guns.txt](assets/guns.txt) lists the guns, and [assets/grenades.txt](assets/grenades.txt) the grenades.

## Install

Close the game and extract the release into your SPT folder. The mod ends up in `BepInEx\plugins\FoxSoundMod`.

## Build

You need the .NET 10 SDK and an SPT 5.0 install that has been started at least once, because the build uses files
BepInEx creates on the first start.

```
dotnet build -c Release -p:TarkovDir=C:\SPT\
```

Add `-p:Deploy=true` to also install it, with the game closed. Existing sound files are left alone.

## License

[MIT](LICENSE)
