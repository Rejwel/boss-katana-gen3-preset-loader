# Writing a preset by hand

A preset is a few lines of text. Write one in Notepad, change one you already have, or copy one from somebody else and press Ctrl+V in the program.

```
## Songs

[Sweet Child]
# Slash: a Les Paul copy into a cranked Marshall, the intro and the start of the solo on the neck pickup.
about    Guns N' Roses, BOOSTER and DELAY for the solo.
guitar   neck, tone 7, tuning Eb
amp      Brown, gain 60, volume 38, bass 48, middle 68, treble 62, presence 50
booster  T-SCREAM, drive 12, tone 0, bottom 0, level 64, off
delay    ANALOG, 380 ms, feedback 18, level 26, off
reverb   PLATE, 2.6 s, level 38
eq       lowmid 250 -2, high cut 8000
ns       25
```

- The numbers are the ones on the knobs, 0 to 100. 55 is a knob at 5.5.
- Leave out what you don't need. No `delay` line, no delay.
- `off` sets an effect up but leaves it switched off, waiting for its button on the amp. Good for solos.
- `#` starts a comment, for example what the song was recorded with. `##` is a heading in the list.
- The order of the lines, capital letters and extra spaces don't matter.

The files are in the `presets` folder, the program has a button that opens it. A file can hold as many presets as you like, each with its own name. Save it and the program reads it again by itself. If a line makes no sense, it says which one and what you can write there, and keeps the last version that worked.

You don't have to do it by hand. The program can copy instructions for an AI chat: paste them there, name a song, and paste the answer back.

## The lines

| Line | What goes in it |
|---|---|
| `[Name]` | Up to 16 plain characters, because the amp can't show accents. Only the name has this limit |
| `about` | What it is for, in a sentence. `opis` is the same in Polish, with ą, ę, ł and all |
| `guitar` | What to set on the guitar: `neck`, `both`, `bridge` or `neck or bridge`, then `volume 7`, `tone 6`, `tuning Eb` if it matters. `both` is the switch in the middle, `neck or bridge` means either will do |
| `amp` | The type, then `gain`, `volume`, `bass`, `middle`, `treble`, `presence`. `variation` after the type is the second version of that amp |
| `booster` | The type, `drive` (0 to 120), `tone` and `bottom` (-50 to 50), `level` |
| `mod`, `fx` | One effect in each, and its settings |
| `delay` | The type, the time (1 to 2000 ms), `feedback`, `level` (0 to 120), `high cut` |
| `reverb` | The type, the time (0.1 to 10 s), `level`, `pre delay` (0 to 500), `low cut`, `high cut` |
| `eq` | The equalizer after the amp: `low cut`, `low`, `lowmid`, `highmid`, `high`, `high cut`, `level`. `lowmid 250 -2` is 250 Hz, two dB down. Gains go from -20 to 20, `lowmid q 2` makes the band narrower |
| `eq in` | The same before the amp |
| `ns` | The noise gate: `12`, or `48, release 15`. Without this line it stays at 15, `ns off` turns it off |
| `chain` | What comes before the amp and in which order. Without this line it's `booster, mod, fx, amp` |

The rest of what Tone Studio shows for these works too. For `amp`: `resonance`, `poweramp variation`. For `booster`: `mix`, `solo`, `solo level`. For `delay`: `direct level`, `tap time`, `mod`, `mod rate`, `mod depth`, `lpf`, `filter`, `feedback phase`, `delay phase`. For `reverb`: `density` (0 to 10), `direct level`, `spring color`, `layer mode`.

There is no line for solo, contour, cabinet resonance, pedals, the effects loop, the second delay and the graphic equalizer after the amp. A sound that uses one of those goes to a .tsl file, the program takes care of that.

## What to choose from

**Amps:** Acoustic, Clean, Pushed, Crunch, Lead, Brown

**Boosters:** MID BOOST, CLEAN BOOST, TREBLE BOOST, CRUNCH OD, NATURAL OD, WARM OD, FAT DS, METAL DS, OCT FUZZ, BLUES DRIVE, OVERDRIVE, T-SCREAM, TURBO OD, DISTORTION, RAT, GUV DS, DST+, METAL ZONE, '60S FUZZ, MUFF FUZZ, HM-2, METAL CORE, CENTA OD

**Delays:** DIGITAL, PAN, STEREO, ANALOG, TAPE ECHO, REVERSE, MODULATE, SDE-3000

**Reverbs:** PLATE, ROOM, HALL, SPRING, MODULATE

**Orders for `chain`:**
- `booster, amp, mod, fx`
- `booster, mod, amp, fx`
- `booster, mod, fx, amp`
- `booster, mod, fx, delay, amp`
- `mod, booster, amp, fx`
- `mod, booster, fx, amp`
- `mod, booster, fx, delay, amp`
- `mod, fx, booster, amp`
- `mod, fx, booster, delay, amp`

**Frequencies:** 20, 25, 31.5, 40, 50, 63, 80, 100, 125, 160, 200, 250, 315, 400, 500, 630, 800, 1000, 1250, 1600, 2000, 2500, 3150, 4000, 5000, 6300, 8000, 10000. `low cut` takes 20 to 800, `high cut` 630 to 10000 and 12500, both also `flat`. `q` is 0.5, 1, 2, 4, 8 or 16.

### Effects for `mod` and `fx`

With the values they start from, so you only write the ones you change: `mod CHORUS, high rate 25`.

| Effect | Settings |
|---|---|
| T.WAH | mode BPF (or LPF), polarity UP (or DOWN), sens 50, freq 35, peak 35, level 50, mix 0 |
| AUTO WAH | mode BPF (or LPF), freq 35, peak 50, rate 50, depth 60, level 50, mix 0 |
| PEDAL WAH | wah type CRY WAH (or VO WAH, FAT WAH, LIGHT WAH, 7STRING WAH, RESO WAH), pedal position 100, pedal min 0, pedal max 100, level 100, mix 0 |
| WAH 95E | pedal position 100, pedal min 0, pedal max 100, level 100, mix 0 |
| COMP | type BOSS COMP (or HI-BAND, LIGHT, D-COMP, ORANGE, FAT, MILD), sustain 50, attack 50, tone 0 (-50 to 50), level 50 |
| LIMITER | type BOSS LIMITER (or RACK 160D, VTG RACK U), attack 0, threshold 30, ratio 11 (0 to 17), release 10, level 30 |
| GRAPHIC EQ | 31hz 0, 62hz 0, 125hz 0, 250hz 0, 500hz 0, 1khz 0, 2khz 0, 4khz 0, 8khz 0, 16khz 0, level 0 (all -20 to 20) |
| PARAMETRIC EQ | low cut flat, low 0, lowmid 400 0, lowmid q 1, highmid 4000 0, highmid q 1, high 0, high cut flat, level 0 (ranges as in eq) |
| GUITAR SIM | type S->H (or H->S, H->HF, S->HOLLOW, H->HOLLOW, S->AC, H->AC, P->AC), low 0 (-50 to 50), high 0 (-50 to 50), level 50, body 50 |
| AC.GUITAR SIM | high 0 (-50 to 50), body 50, low 0 (-50 to 50), level 50 |
| AC.PROCESSOR | type 1 (0 to 3), bass 0, middle 0, middle freq 800, treble 0, presence 0 (all four -50 to 50), level 50 |
| SLOW GEAR | sens 45, rise time 50, level 60 |
| WAVE SYNTH | wave 0 (or 1), cutoff 40, resonance 30, filter sens 40, filter decay 50, filter depth 50, synth level 25, mix 0 |
| OCTAVE | range 0 (0 to 3), level 62, mix 100 |
| HEAVY OCTAVE | 1oct level 50, 2oct level 0, mix 100 |
| PITCH SHIFTER | voice 1VOICE (or 2VOICE), pitch1 0 (-24 to 24), fine1 10 (-50 to 50), pre delay1 0 (0 to 300), level1 70, mode1 1 (0 to 3), pitch2 0, fine2 -10, pre delay2 0, level2 70, mode2 1, feedback1 0, mix 100 |
| HARMONIST | voice 1 (0 or 1), harmony1 12 (0 to 29), pre delay1 0 (0 to 300), level1 70, harmony2 7, pre delay2 0, level2 80, feedback1 0, mix 100 |
| PEDAL BEND | pitch 12 (-24 to 24), pedal position 50, level 100, mix 0 |
| CHORUS | low rate 43, low depth 46, low level 75, low pre delay 3 (0 to 80), high rate 33, high depth 48, high level 65, high pre delay 3 (0 to 80), xover freq 4 (0 to 16), mix 80 |
| DC-30 | select CHORUS (or ECHO), input volume 50, chorus intensity 50, echo repeat rate 400 (40 to 600), echo intensity 50, echo volume 100, tone 50, output 0 (or 1) |
| PHASER | type 4STAGE (or 8STAGE, 12STAGE, BiPHASE), rate 70, depth 40, manual 55, resonance 0, step rate -1 (-1 to 100), level 100, mix 0 |
| PHASER 90E | script 1 (or 0), speed 50 |
| FLANGER | rate 31, depth 40, manual 82, resonance 50, low cut 0 (0 to 10), level 60, mix 0 |
| FLANGER 117E | manual 45, width 50, speed 50, regen 80 |
| UNI-V | rate 70, depth 60, level 100 |
| ROTARY | rate 85, depth 60, level 50 |
| TREMOLO | wave shape 70, rate 85, depth 65, level 50 |
| VIBRATO | rate 80, depth 45, level 50 |
| SLICER | pattern 0 (0 to 19), rate 50, trigger sens 50, level 50, mix 0 |
| RING MOD | mode 0 (or 1), frequency 50, level 100, mix 100 |
| HUMANIZER | mode 1 (or 0), vowel1 0 (0 to 4), vowel2 2 (0 to 4), sens 50, rate 80, depth 100, manual 50, level 100 |

In GUITAR SIM, S is a single coil, H a humbucker, AC an acoustic and P a piezo.

## Where to start with humbuckers

| Amp | gain | volume |
|---|---|---|
| Clean | 30 to 46 | 95 |
| Acoustic | 40 | 95 |
| Pushed | 45 to 75 | 54 to 60 |
| Crunch | 30 to 50 | 66 at gain 34, 54 at gain 54 |
| Lead | 58 to 66 | 42 to 46 |
| Brown | 55 to 62 | 36 to 40 |

The volumes are there so that you can switch between presets without a jump. Clean, Acoustic, Crunch and Brown are set by ear on a KATANA-50 with a Les Paul, the other two are worked out from them. Humbuckers are hot, so when in doubt take less gain.

- `bass` 46 to 56, less on the neck pickup. `middle` 46 to 66, `treble` 44 to 60, `presence` 36 to 50. The speaker cuts the top by itself, so below that it gets muffled.
- A clean sound likes `mod COMP, sustain 40, attack 60, level 60`. With its `level` under 50 the whole preset gets quieter.
- A booster that only pushes the amp: `drive` 5 to 25, `level` 58 to 70. As the main distortion: `drive` 30 to 60.
- `ns` 8 to 14 for clean sounds and light crunch, 18 to 25 with more gain, 35 for heavy chords, 45 to 50 for fast palm mutes. Too much of it eats quiet notes.
- Reverb for tight riffs: ROOM, `level` 10 to 14. For solos: HALL or PLATE, `level` 28 to 44. For songs that swim in space: HALL, 2.2 to 3.5 s, `level` 36 to 64.
- A delay in time with the song: 30000 divided by the tempo is an eighth note in ms. `level` 22 to 36 behind a solo, 50 when it belongs to the rhythm.
- A lot of gain: `eq low cut 80, high cut 8000`.
- The neck pickup booms: `eq lowmid 250 -2`.
- Clean sounds too dark: `fx GUITAR SIM, type H->S`. If your guitar can split its coils, use one or the other, not both.
- An acoustic guitar out of humbuckers: the Acoustic amp with `treble` 68 and `presence` 64, `fx AC.GUITAR SIM, high 24, body 36` and `eq highmid 4000 4, high 4`. With ordinary values it comes out very muffled.
- HEAVY OCTAVE makes odd noises on the lowest strings. For a heavier riff there use `bass` and `eq lowmid 200 3`.

They are starting points. Your ears have the last word.
