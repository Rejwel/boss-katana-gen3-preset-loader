<img src="docs/img/header.svg" width="100%" alt="An amp panel. The preset changes from CLEAN to BLUES to METAL, the knobs and the effect lights follow.">

### Katana Preset Loader

Click a preset on your PC and your Katana Gen 3 plays it, over Bluetooth or a USB cable. The channels in the amp stay as they were until you press save, so you can click through the whole list and change nothing. No importing in the phone app.

<img src="docs/img/clicking.gif" width="100%" alt="Clicking through presets in the program. The knobs on the screen turn to the new settings.">

The knobs on the screen turn with every preset. The ones on the amp have no motors, so ignore where they point.

### Get it running

Download the zip from [Releases](https://github.com/Rejwel/boss-katana-gen3-preset-loader/releases/latest), unpack it and start `KatanaPresetLoader.exe`. Your presets will live in a folder next to it, so don't start it from inside the zip.

Windows may say it doesn't recognise the program. That's true, the file isn't signed. Click *More info*, then *Run anyway*. If you have Smart App Control on, it won't let you.

Or build it yourself: download the code, double-click `build.cmd`, and a few seconds later the program is in `out`. No Visual Studio needed, the compiler is already in Windows.

### Connect the amp

For Bluetooth, plug the BT-DUAL into the amp and switch Bluetooth off on your phone. The adapter talks to one device at a time, and a phone that knows it is always faster. Leave the button on the adapter alone, that one is for playing music through the amp.

For USB, install the [driver from BOSS](https://www.boss.info/global/support/by_product/katana-50_gen_3/updates_drivers/) and close Tone Studio.

Switch the amp on and the program finds it.

### Presets are text

```
[Crazy Train]
# Rhoads: an MXR Distortion+ into a Marshall, the parts played several times over.
about    Ozzy with Randy Rhoads, DELAY makes it sound like two guitars.
guitar   bridge
amp      Crunch, gain 54, volume 51, bass 50, middle 66, treble 60, presence 50
booster  DST+, drive 30, tone 5, bottom 0, level 60
delay    DIGITAL, 28 ms, feedback 0, level 40
reverb   PLATE, 1.5 s, level 20
eq       low cut 63, high cut 8000
ns       35
```

Copy that, press Ctrl+V in the program and it plays. The names and numbers are the ones from the BOSS app, and [docs/recipes.md](docs/recipes.md) has them all.

Presets live in ordinary text files. Open one in Notepad, change the gain, save it, and the amp follows. Eighteen come with the program, made for humbuckers. Got a `.tsl` from [Tone Exchange](https://bosstoneexchange.com/)? Drag it onto the window.

The amp can't turn the knobs on your guitar, so the program shows them next to the name: which pickup, how much volume and tone. Set them there to what works for you and save.

### Let an AI write them

Say *"add the solo from Comfortably Numb"* and the preset shows up in your list, already playing. For that the program works as an MCP server, so any AI app that speaks MCP can use it. In Claude Code it takes one line:

```
claude mcp add --scope user katana -- "C:\path\to\KatanaPresetLoader.exe" --mcp
```

For Claude Desktop, Cursor and the others: *Add a preset*, *Let an AI add presets itself*, and paste what you get into their MCP settings.

<img src="docs/img/ai.gif" width="100%" alt="A new preset appears in the list by itself and the amp starts playing it.">

You can give it a recording too, and say which part you mean, or just play the song on your PC and tell it to listen. An AI can't hear, so the program measures the passage for it: tempo, echo, highs and lows, how long it rings on. Either way you get a good guess, not the record. Tell it *"less gain, a bit darker"* and play on, the amp follows.

The instructions it reads come with five presets that I corrected by ear on my own amp, and with what the first tries got wrong: too much gain, too quiet, too dry, too dark.

It can add and change presets in the list. It can't touch what's stored in the amp.

No MCP? *Copy the instructions for an AI chat* does it by hand: paste them into any chat, say which song, and paste the answer into the program.

### Keep a sound in the amp

The channels of your amp are at the bottom of the window. *Save here* puts the sound you hear into that one. The sound it replaces goes to your list first, and the button turns into *Undo*.

This is the one thing I haven't tried on a real amp yet, so back up your channels in Tone Studio first. Over Bluetooth it may also give up halfway. Before it replaces a sound the program reads the old one, and the BT-DUAL sometimes hangs on that. The channel stays as it was, but you have to switch the amp off and on.

### Which amps

Made for the KATANA-50 Gen 3, because that's the one I have. I use it with a BT-DUAL on Windows 11 and haven't tried the USB cable yet. The other Gen 3 models (100, 100/212, Head, Artist, 50 EX) keep their sounds the same way and should work. MkI and MkII speak a different language and won't.

### How it works

It does what BOSS's own editor does: short MIDI messages put new numbers into the part of the amp's memory that holds the sound you're hearing. Saving is a separate message, sent only when you press the button. [docs/protocol.md](docs/protocol.md) has the whole map.

### Thanks

BOSS doesn't publish any of this. It was worked out by the people behind [katana-studio](https://github.com/Jannes105/katana-studio) (very careful measurements), [KataTone](https://github.com/jpbarraca/katatone) (how to save a channel over Bluetooth), [katana-control](https://github.com/ghostbust555/katana-control) (the range of every setting) and [katana-linux](https://github.com/arthurcruzd/katana-linux) (how to reach the BT-DUAL in the first place). If you're on Android or Linux, one of those is your program.

### Licence

[MIT](LICENSE). This is a hobby project and has nothing to do with BOSS or Roland. BOSS, KATANA and Tone Studio are their trademarks.
