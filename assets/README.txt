FOX SOUND MOD 4.0.0 - gunshots, reload and handling sounds, grenades, casings, menu, item and gear sounds

GUNSHOTS
Put .wav files in   weapons\{gun}\   and restart the game. Remove them to get the original sound back.
guns.txt lists every gun with the folder it uses. Make the folder if it is not there yet; a gun without one keeps
its original sounds. To let two guns share sounds, write the same folder behind both in guns.txt.
Updating the mod overwrites guns.txt, so keep a copy if you change it.

FILE NAMES
  outdoor_close_1.wav             you, or someone near you, firing outdoors
  outdoor_distant_1.wav           outdoors, further away
  outdoor_far_1.wav               outdoors, very far away
  indoor_close_1.wav              indoors, near
  indoor_distant_1.wav            indoors, further away
  indoor_far_1.wav                indoors, very far away
  silenced_outdoor_close_1.wav    the same with a suppressor (there is no "far" one)
  silenced_outdoor_distant_1.wav
  silenced_indoor_close_1.wav
  silenced_indoor_distant_1.wav

- Add _2, _3 and so on for variations; the game picks between them at random. One file is enough.
- A sound you leave out keeps the original. If you add any file for a sound, all of its originals are replaced.
- The crack must start right at the beginning of the file, or the shot sounds late in the game.
- Each file is one shot including its tail (the echo). There are no separate tail files.
  Original lengths (M4A1): outdoor about 2 s, indoor about 1.5 s, suppressed about 0.8 to 1.4 s.
- Format: WAV, 44100 Hz, 16 bit. Originals are stereo for close and outdoor far, mono for the rest. No MP3.

RELOAD AND HANDLING SOUNDS
Put .wav files in   weapons\{gun}\handling\   and restart the game. The main ones:
  SndMagOut_1.wav        magazine leaves the gun
  SndMagIn_1.wav         magazine goes into the gun
  SndMagPullOut_1.wav    taking a magazine from the rig
  SndMagSbrosnik_1.wav   stowing the old magazine
  SndBoltOut_1.wav       pulling the bolt back
  SndBoltIn_1.wav        bolt goes forward
  SndBoltInFast_1.wav    bolt slams forward
  SndSelector_1.wav      fire mode switch
  SndDryFire_1.wav       trigger pull on an empty gun
  SndDraw_1.wav          taking the weapon out
  SndHolster_1.wav       putting the weapon away
The names are the game's own. Variations (_2, _3) work here too, and a sound you leave out keeps the original.

GRENADES
grenades.txt lists every grenade and explosion with the folder it uses, under   grenades\
- Explosions: the same file names as gunshots, such as outdoor_close_1.wav (no "silenced" ones). The game gives several grenades
  the same explosion, so those cannot be told apart; grenades.txt says which.
- In the hands: put the files in the folder's   handling\   folder. The main ones are SndPin_1.wav (pulling the pin),
  SndLever_1.wav (the lever flies off) and SndThrow_1.wav.
Updating the mod overwrites grenades.txt, so keep a copy if you change it.

RAISING THE SIGHTS
The rattle when aiming, one set for each kind of gun, in   aiming\   : aim_on_riffle_01.wav to _18 (rifles, shotguns, launchers; the
game spells it "riffle"), aim_on_smg_01 to _11, aim_on_machinegun_01 to _12, aim_on_pistol_01 to _08.

CASINGS HITTING THE GROUND
Put files in   casings\{size}\   named after the surface: concrete, metal, soil, wood or plastic, for example
casings\556mm\concrete_1.wav (then _2, _3 and so on). The game has four sizes, shared by all guns of that size:
  9mm     pistol rounds, also .45, .50 AE and 9x39
  556mm   all rifle rounds, from 5.45 and 5.56 to 7.62 and .338, also 4.6, 5.7 and 7.62x25
  12cal   shotgun shells and flares
  Heavy   12.7 mm (.50 BMG, 12.7x55, 12.7x108) and launcher grenades

MENU SOUNDS
Put .wav files in   ui\   and restart the game. The main ones:
  ButtonClick_1.wav            most buttons
  ButtonBottomBarClick_1.wav   the bar at the bottom of the menu
  ButtonOver_1.wav             moving the mouse over a button
The names are the game's own. Some screens use other sounds. To find the name of one, make the sound in the game, then
look in BepInEx\LogOutput.log for "menu sound in use" (each name is listed the first time it plays).
Variations (_2, _3) work here too. Remove the files to get the original sounds back.

ITEM SOUNDS
Put .wav files in   items\   named exactly like the game's own sound, for example  mag_plastic_pickup.wav  (no number behind it).
These are the sounds of picking up, dropping, moving and using items, and of searching containers.
Splints use the bandage sounds (med_bandage_pickup and so on); the game itself gives them the generic ones.

GEAR SOUNDS
Put .wav files in   gear\   named like the game's own sound: gear_stereo1.wav (moving) and gear_fast_stereo1.wav (running).
The game has more numbers than you may have files; the missing ones reuse yours, so no original is mixed in.

MENU MUSIC
Put 16-bit .wav files in   music\   with any name. They play in random order instead of the game's menu music, also
instead of seasonal music. There can be a few seconds of silence before a track starts. Empty the folder to get the
original music back.

NOT WORKING?
Open BepInEx\LogOutput.log and look for "Fox-FoxSoundMod". A gun's files are read when the gun is first used;
the log then says how many were loaded and which ones were ignored, and why.
