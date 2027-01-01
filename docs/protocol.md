# How a Katana Gen 3 talks

Notes for whoever wants to build something for this amp. BOSS doesn't publish any of it, so nearly everything below was worked out and measured by the people behind four other projects. The letters after a statement say which one it comes from.

| Letters | Project | Measured on |
|---|---|---|
| KS | [katana-studio](https://github.com/Jannes105/katana-studio) | KATANA-100 Gen 3 over USB |
| KT | [KataTone](https://github.com/jpbarraca/katatone) | KATANA-50 Gen 3 over USB and Bluetooth |
| KL | [katana-linux](https://github.com/arthurcruzd/katana-linux) | KATANA-50 Gen 3 with a BT-DUAL |
| KC | [katana-control](https://github.com/ghostbust555/katana-control) | a Gen 3 over USB |

Over Bluetooth I have used part of it on my own KATANA-50 Gen 3. What held true there, and what I could check without an amp, is [at the end](#what-has-been-checked-here).

## Messages

Everything is MIDI system exclusive in Roland's usual shape (KS, KT, KL). Numbers written `like this` are hexadecimal, the others are ordinary ones.

```
F0 41 10 01 05 07 <command> <address, 4 bytes> <data> <checksum> F7
```

Command `12` puts data at an address. Command `11` asks for what is there, and instead of data it carries the number of bytes you want, also as 4 bytes. The amp answers a question with a `12`.

Bytes inside a message stay below `80`, so addresses and sizes are four 7-bit digits: after `00 7F` comes `01 00`. Turn them into one number before adding anything. Adding byte by byte works until it doesn't.

The checksum is what it takes to bring the sum of address and data up to a multiple of 128, so 0 when it already is one.

A few complete messages, printed by [SysEx.cs](../src/Midi/SysEx.cs):

| To say | Send |
|---|---|
| Who are you | `F0 7E 7F 06 01 F7` |
| Editor mode on | `F0 41 10 01 05 07 12 7F 00 00 01 01 7F F7` |
| Send me the whole sound that is playing | `F0 41 10 01 05 07 11 20 00 00 00 00 02 00 00 5E F7` |
| Gain of the playing sound to 54 | `F0 41 10 01 05 07 12 20 00 06 00 36 24 F7` |
| Switch to bank B, CH1 | `F0 41 10 01 05 07 12 7F 00 01 00 00 05 7B F7` |
| Keep the playing sound in bank A, CH1 | `F0 41 10 01 05 07 12 7F 00 01 04 00 01 7B F7` |

## Which amp is it

A KATANA-100 answers "who are you" with `F0 7E 10 06 02 41 07 05 00 00 06 00 00 00 F7` (KS). Byte 10, counting from zero, is the model (KT).

| Byte 10 | Model | Channels in a bank |
|---|---|---|
| `05` | KATANA-50 Gen 3 | 2 |
| `06` | KATANA-100 Gen 3 | 4 |
| `07` | KATANA-100/212 Gen 3 | 4 |
| `08` | KATANA-HEAD Gen 3 | 4 |
| `09` | KATANA Artist Gen 3 | 4 |
| `0A` | KATANA-50 EX Gen 3 | 4 |
| `0B` | KATANA Artist HEAD Gen 3 | 4 |

## Where things are

| Address | What is there | From |
|---|---|---|
| `00 00 00 00` | the selected slot, two bytes `00 0n` | KS |
| `10 00 00 00` | system settings: global EQ, USB levels, line out, pedals. This program leaves them alone. | KS |
| `20 00 00 00` | the sound that is playing | KS, KT, KL |
| `20 10 00 00` | the stored sounds, one after another | KS |
| `7F 00 00 00` | editor level, reads 1 | KS |
| `7F 00 00 01` | editor mode, 1 is on | KS |
| `7F 00 01 00` | write `00 0n` here to select a slot | KS, KL |
| `7F 00 01 04` | write `00 0n` here to keep the playing sound in a slot | KS, KT, KL |
| `7F 01 01 01` to `05` | lights of BOOSTER, MOD, FX, DELAY and REVERB: 0 to 2 for the colour, 3 for off | KS |

Slots have the same numbers on every model. A KATANA-50 just doesn't have 3, 4, 7 and 8 (KT). KS found slots 0 to 8 where this table says, on a KATANA-100.

| Slot | Channel | Kept at |
|---|---|---|
| 0 | PANEL | `20 10 00 00` |
| 1 | bank A, CH1 | `20 20 00 00` |
| 2 | bank A, CH2 | `20 30 00 00` |
| 3 | bank A, CH3 | `20 40 00 00` |
| 4 | bank A, CH4 | `20 50 00 00` |
| 5 | bank B, CH1 | `20 60 00 00` |
| 6 | bank B, CH2 | `20 70 00 00` |
| 7 | bank B, CH3 | `21 00 00 00` |
| 8 | bank B, CH4 | `21 10 00 00` |

Slot 9, at `21 20 00 00`, is called PREVIEW. Leave it alone.

## Playing without saving

Write to the sound at `20 00 00 00` and you hear it. The stored sounds stay as they were, and as soon as the amp switches channel, what you wrote is gone (KT).

The amp doesn't confirm these writes and doesn't echo them. The only way to be sure is to read back (KS).

One question can cover many blocks. Ask for `00 02 00 00` bytes from `20 00 00 00` and 80 answers come, one for each block, in about 0.27 s over USB (KS). Over Bluetooth the same thing takes around 16 s (KT), so ask for less there.

Over USB the amp keeps up with messages sent back to back. Tone Studio still waits 20 ms after each one, plus a millisecond for every three bytes or so (KS).

## Keeping a sound in a slot

Get the sound playing first, then write the slot number to `7F 00 01 04`. The amp copies what is playing into that slot and answers at the same address, twice within a few milliseconds. KS did this with editor mode on and only for the selected slot, KT stores into any of them. Writing straight to the slot's own address looks like it works, but the amp takes the message and keeps the old sound (KT).

## Knobs and buttons on the amp

The amp says nothing about its own knobs until editor mode is on. From then on every turned knob arrives as a `12` at the address of that setting, and every change of channel as a `12` at `00 00 00 00`. The new sound itself doesn't come along, you have to ask for it. Reading and writing work with editor mode off too. Switching the amp off switches editor mode off (all KS).

## Numbers

A setting is one byte. Those that go below zero are stored counting from their minimum, so a tone of -50 to 50 travels as 0 to 100. Times in milliseconds take four bytes with one hex digit in each: 400 ms is `00 01 09 00`. The name is 16 plain ASCII characters, 32 to 125, padded with spaces (KS).

Reverb time counts tenths of a second and starts at 0.1 s. The pre delays inside CHORUS count half milliseconds (KS).

## Three colours

The button of an effect steps through three colours, and each colour is a complete set of settings with its own block. COLOR says which one is in use, SW says whether the effect is on (KS).

| Blocks | Belong to |
|---|---|
| BOOSTER(1-3) | BOOSTER |
| FX(1-3) and FX_DETAIL(1-3) | MOD |
| FX(4-6) and FX_DETAIL(4-6) | FX |
| DELAY(1-3) | DELAY |
| DELAY(4-6) | the second delay, which follows the colour of REVERB |
| REVERB(1-3) | REVERB |

MOD and FX choose from the same 31 effects. FX holds the number of the chosen one, FX_DETAIL has the settings of all 31 side by side.

## Order of the effects

The chain setting in OTHER picks one of nine orders by saying what stands before the amp. The rest follows after it: mod, fx, delay, reverb (KS, KL).

| No. | Before the amp |
|---|---|
| 0 | booster |
| 1 | booster, mod |
| 2 | booster, mod, fx |
| 3 | booster, mod, fx, delay |
| 4 | mod, booster |
| 5 | mod, booster, fx |
| 6 | mod, booster, fx, delay |
| 7 | mod, fx, booster |
| 8 | mod, fx, booster, delay |

The two EQs stand before the amp when their position is 0 and after it when it is 1 (KS).

## Traps

The second delay and the reverb's layer mode are tied together. Change SW / delay2 or REVERB / layer mode and the amp changes the other one by itself, without a word (KS).

SOLO_DELAY is there for the KATANA Artist. Every Gen 3 sound carries it, but a KATANA-100 ignores what you write there (KS).

The two PATCH_KNOB blocks at the end hold the positions of the effect knobs and are not for writing (KS).

## Bluetooth

The BT-DUAL is an ordinary Bluetooth LE MIDI device and needs no special greeting (KT, KL).

| What | Value |
|---|---|
| Name | `KATANA 3 MIDI` |
| Service | `03B80E5A-EDE8-4B33-A751-6CE34EC4C700` |
| Characteristic | `7772E5DB-3868-4112-A1A9-F2669D106BF3` |

The button on the adapter starts `KATANA 3 Audio`, which plays music through the amp and carries no MIDI. The adapter holds one connection at a time. It sends nothing back until the two are paired (all KL).

What I saw on mine, from Windows 11:

- Switching on messages fails with error `0F` until the two are paired. Pairing takes no code, a program can confirm it by itself.
- Closing the app on the phone isn't enough. A phone that knows the adapter takes it the moment the amp is switched on, so its Bluetooth has to be off. Windows 11 can wait for a paired adapter the same way, with `GattSession.MaintainConnection`.
- The adapter offers packets of 96 bytes but sends its answers three bytes at a time, a dozen packets every 15 ms at best. A whole sound takes about 5 s, and the part of it that you can hear, 2 s.
- Reading all the stored channels often makes it hang: four times out of six in one evening, with one question on the way as well as with ten. The answers stop halfway and Windows drops the connection after 2 s of silence. The adapter may show up again within a minute, but mostly the amp says nothing until it has been switched off and on. It never happened while I was playing presets, which reads back only the sound that plays, and that went on for more than half an hour.
- A question that ends in the middle of a four-digit number seems to get no answer. 32 bytes from `1C 40` of a stored channel: silence. 29 bytes from the same place: an answer.

Messages longer than one packet are cut up the way the Bluetooth MIDI standard says. `T` is the time in milliseconds, 13 bits of it. The smallest packet has room for 20 bytes.

```
first   80|T>>7  80|T&7F  F0 41 10 01 05 07 ...
next    80|T>>7  ...
last    80|T>>7  ...  80|T&7F  F7
```

Once the adapter is paired, Windows opens it as a MIDI port of its own and [may not let go of the Bluetooth service](https://microsoft.github.io/MIDI/kb/ble-midi-transport-architecture/). Then the way in is that MIDI port.

## USB

Windows needs BOSS's driver. The port is called KATANA3 and only one program can have it open, so Tone Studio has to be closed. A KATANA-100 shows up as `0582:02F0` (KS).

## .tsl files

They are JSON (KS):

```
{ "name": "...", "formatRev": "0000", "device": "KATANA Gen3",
  "data": [[ { "memo": {...}, "paramSet": { "PATCH%COM": ["4B", "41", ...], ... } }, ... ]] }
```

One entry for each sound, with all 80 blocks under the names from the table below and `PATCH%` in front. Boss writes them in the order of the table, except that the two PATCH_KNOB blocks come right after COLOR.

## The map

A sound is 80 blocks, 2649 bytes, and a new block starts every `00 02 00`. BOOSTER(1-3) is three blocks: the first at `00 0A 00`, the second at `00 0C 00`, the third at `00 0E 00`.

To get an address, add that to the start of the sound. Gain is byte 0 of AMP, so in the playing sound it sits at `20 00 06 00`. The number before a setting is its place in the block, the range is what an editor shows. Types, cuts, frequencies and q count through the lists further down.

The tables are printed from [Layout.cs](../src/Patch/Layout.cs), which goes back to the list in KC.

| Offset&nbsp;(hex) | Block | Bytes | Settings |
|---|---|---|---|
| `00 00 00` | COM | 16 | the name |
| `00 02 00` | OTHER | 3 | 0 chain (0 to 8); 1 cabinet resonance (0 to 2); 2 master key (0 to 11) |
| `00 04 00` | COLOR | 5 | 0-4 booster, mod, fx, delay, reverb (0 to 2) |
| `00 06 00` | AMP | 10 | 0-5 gain, volume, bass, middle, treble, presence (0 to 100); 6 poweramp variation (0 to 1); 7 type (0 to 5); 8 resonance (0 to 100); 9 variation (0 to 1) |
| `00 08 00` | SW | 6 | 0-5 booster, mod, fx, delay, delay2, reverb (0 to 1) |
| `00 0A 00` | BOOSTER(1-3) | 8 | 0 type (0 to 22); 1 drive (0 to 120); 2-3 bottom, tone (-50 to 50); 4 solo (0 to 1); 5-7 solo level, effect level, direct mix (0 to 100) |
| `00 10 00` | FX(1-6) | 1 | 0 type (0 to 30) |
| `00 1C 00` | FX_DETAIL(1-6) | 225 | all 31 effects one after another, see the next table |
| `00 28 00` | DELAY(1-6) | 17 | 0 type (0 to 7); 1-4 time in ms (1 to 2000); 5 feedback (0 to 100); 6 high cut (0 to 14); 7 effect level (0 to 120); 8-11 direct level, tap time, mod rate, mod depth (0 to 100); 12-16 lpf, filter, feedback phase, delay phase, mod (0 to 1) |
| `00 34 00` | REVERB(1-3) | 13 | 0 type (0 to 4); 1 layer mode (0 to 2); 2 time (1 to 100); 3-6 pre delay in ms (0 to 500); 7 low cut (0 to 17); 8 high cut (0 to 14); 9 density (0 to 10); 10-12 effect level, direct level, spring color (0 to 100) |
| `00 3A 00` | SOLO_COM | 2 | 0 on (0 to 1); 1 effect level (0 to 100) |
| `00 3C 00` | SOLO_EQ | 10 | 0-1 position, on (0 to 1); 2 low cut (0 to 17); 3 low gain (-24 to 24); 4 mid freq (0 to 27); 5 mid q (0 to 5); 6-7 mid gain, high gain (-24 to 24); 8 high cut (0 to 14); 9 level (-24 to 24) |
| `00 3E 00` | SOLO_DELAY | 14 | 0-1 on, carryover (0 to 1); 2-5 time in ms (1 to 2000); 6 feedback (0 to 100); 7 effect level (0 to 120); 8 direct level (0 to 100); 9 filter (0 to 2); 10 high cut (0 to 14); 11 mod (0 to 1); 12-13 mod rate, mod depth (0 to 100) |
| `00 40 00` | CONTOUR_COM | 1 | 0 select (0 to 3) |
| `00 42 00` | CONTOUR(1-3) | 2 | 0 type (0 to 3); 1 freq shift (-50 to 50) |
| `00 48 00` | PEDALFX_COM | 3 | 0-1 position, on (0 to 1); 2 type (0 to 2) |
| `00 4A 00` | PEDALFX | 15 | 0 wah type (0 to 5); 1-5 wah position, wah min, wah max, wah level, wah direct mix (0 to 100); 6 bend pitch (-24 to 24); 7-14 bend position, bend level, bend direct mix, ewah position, ewah min, ewah max, ewah level, ewah direct mix (0 to 100) |
| `00 4C 00` | EQ_EACH(1-2) | 3 | 0-2 position, on, type (0 to 1) |
| `00 50 00` | EQ_PEQ(1-2) | 11 | 0 low cut (0 to 17); 1 low gain (-20 to 20); 2 lowmid freq (0 to 27); 3 lowmid q (0 to 5); 4 lowmid gain (-20 to 20); 5 highmid freq (0 to 27); 6 highmid q (0 to 5); 7-8 highmid gain, high gain (-20 to 20); 9 high cut (0 to 14); 10 level (-20 to 20) |
| `00 54 00` | EQ_GE10(1-2) | 11 | 0-10 31hz, 62hz, 125hz, 250hz, 500hz, 1khz, 2khz, 4khz, 8khz, 16khz, level (-24 to 24) |
| `00 58 00` | NS | 3 | 0 on (0 to 1); 1-2 threshold, release (0 to 100) |
| `00 5A 00` | SENDRETURN | 5 | 0 on (0 to 1); 1 position (0 to 2); 2 mode (0 to 1); 3-4 send level, return level (0 to 100) |

The rest says what pedals, footswitches and effect knobs control. This program passes it through untouched, KS [has the details](https://github.com/Jannes105/katana-studio/blob/main/docs/protocol-notes.md). The last two blocks hold the positions of the effect knobs, -1 to 100.

| Offset&nbsp;(hex) | Block | Bytes |
|---|---|---|
| `00 5C 00` | ASSIGN_KNOBS | 34 |
| `00 5E 00` | ASSIGN_EXPPDL_FUNC | 1 |
| `00 60 00` | ASSIGN_EXPPDL_DETAIL | 34 |
| `00 62 00` | ASSIGN_EXPPDL_MIN | 49 |
| `00 64 00` | ASSIGN_EXPPDL_MAX | 49 |
| `00 66 00` | ASSIGN_FS | 2 |
| `00 68 00` | ASSIGN_GAFCFS(1-2) | 3 |
| `00 6C 00` | ASSIGN_GAFCEXPPDL1_FUNC(1-2) | 1 |
| `00 70 00` | ASSIGN_GAFCEXPPDL1_DETAIL(1-2) | 34 |
| `00 74 00` | ASSIGN_GAFCEXPPDL1_MIN(1-2) | 49 |
| `00 78 00` | ASSIGN_GAFCEXPPDL1_MAX(1-2) | 49 |
| `00 7C 00` | ASSIGN_GAFCEXPPDL2_FUNC(1-2) | 1 |
| `01 00 00` | ASSIGN_GAFCEXPPDL2_DETAIL(1-2) | 34 |
| `01 04 00` | ASSIGN_GAFCEXPPDL2_MIN(1-2) | 49 |
| `01 08 00` | ASSIGN_GAFCEXPPDL2_MAX(1-2) | 49 |
| `01 0C 00` | ASSIGN_GAFCEXPPDL3_FUNC(1-2) | 1 |
| `01 10 00` | ASSIGN_GAFCEXPPDL3_DETAIL(1-2) | 34 |
| `01 14 00` | ASSIGN_GAFCEXPPDL3_MIN(1-2) | 49 |
| `01 18 00` | ASSIGN_GAFCEXPPDL3_MAX(1-2) | 49 |
| `01 1C 00` | PATCH_KNOB_READONLY | 5 |
| `01 1E 00` | PATCH_KNOB_SOLO_DELAY_READONLY | 1 |

### Effects in MOD and FX

| No. | Effect | Settings |
|---|---|---|
| 0 | T.WAH | 0 mode (0 LPF, 1 BPF); 1 polarity (0 DOWN, 1 UP); 2-6 sens, freq, peak, direct mix, effect level (0 to 100) |
| 1 | AUTO WAH | 7 mode (0 LPF, 1 BPF); 8-13 freq, peak, rate, depth, direct mix, effect level (0 to 100) |
| 2 | PEDAL WAH | 14 wah type (0 CRY WAH, 1 VO WAH, 2 FAT WAH, 3 LIGHT WAH, 4 7STRING WAH, 5 RESO WAH); 15-19 pedal position, pedal min, pedal max, effect level, direct mix (0 to 100) |
| 3 | COMP | 20 type (0 BOSS COMP, 1 HI-BAND, 2 LIGHT, 3 D-COMP, 4 ORANGE, 5 FAT, 6 MILD); 21-22 sustain, attack (0 to 100); 23 tone (-50 to 50); 24 level (0 to 100) |
| 4 | LIMITER | 25 type (0 BOSS LIMITER, 1 RACK 160D, 2 VTG RACK U); 26-27 attack, threshold (0 to 100); 28 ratio (0 to 17); 29-30 release, level (0 to 100) |
| 5 | GRAPHIC EQ | 31-41 31hz, 62hz, 125hz, 250hz, 500hz, 1khz, 2khz, 4khz, 8khz, 16khz, level (-20 to 20) |
| 6 | PARAMETRIC EQ | 42 low cut (0 to 17); 43 low gain (-20 to 20); 44 lowmid freq (0 to 27); 45 lowmid q (0 to 5); 46 lowmid gain (-20 to 20); 47 highmid freq (0 to 27); 48 highmid q (0 to 5); 49-50 highmid gain, high gain (-20 to 20); 51 high cut (0 to 14); 52 level (-20 to 20) |
| 7 | GUITAR SIM | 53 type (0 S->H, 1 H->S, 2 H->HF, 3 S->HOLLOW, 4 H->HOLLOW, 5 S->AC, 6 H->AC, 7 P->AC); 54-55 low, high (-50 to 50); 56-57 level, body (0 to 100) |
| 8 | SLOW GEAR | 58-60 sens, rise time, level (0 to 100) |
| 9 | WAVE SYNTH | 61 wave (0 to 1); 62-68 cutoff, resonance, filter sens, filter decay, filter depth, synth level, direct mix (0 to 100) |
| 10 | OCTAVE | 69 range (0 to 3); 70-71 effect level, direct mix (0 to 100) |
| 11 | PITCH SHIFTER | 72 voice (0 1VOICE, 1 2VOICE); 73 mode1 (0 to 3); 74 pitch1 (-24 to 24); 75 fine1 (-50 to 50); 76-79 pre delay1 in ms (0 to 300); 80 level1 (0 to 100); 81 mode2 (0 to 3); 82 pitch2 (-24 to 24); 83 fine2 (-50 to 50); 84-87 pre delay2 in ms (0 to 300); 88-90 level2, feedback1, direct mix (0 to 100) |
| 12 | HARMONIST | 91 voice (0 to 1); 92 harmony1 (0 to 29); 93-96 pre delay1 in ms (0 to 300); 97 level1 (0 to 100); 98 harmony2 (0 to 29); 99-102 pre delay2 in ms (0 to 300); 103-105 level2, feedback1, direct mix (0 to 100); 106-129 c1, db1, d1, eb1, e1, f1, fs1, g1, ab1, a1, bb1, b1, c2, db2, d2, eb2, e2, f2, fs2, g2, ab2, a2, bb2, b2 (-24 to 24) |
| 13 | AC.PROCESSOR | 130 type (0 to 3); 131-132 bass, middle (-50 to 50); 133 middle freq (0 to 27); 134-135 treble, presence (-50 to 50); 136 level (0 to 100) |
| 14 | PHASER | 137 type (0 4STAGE, 1 8STAGE, 2 12STAGE, 3 BiPHASE); 138-141 rate, depth, manual, resonance (0 to 100); 142 step rate (-1 to 100); 143-144 effect level, direct mix (0 to 100) |
| 15 | FLANGER | 145-148 rate, depth, manual, resonance (0 to 100); 149 low cut (0 to 10); 150-151 effect level, direct mix (0 to 100) |
| 16 | TREMOLO | 152-155 wave shape, rate, depth, level (0 to 100) |
| 17 | ROTARY | 156-158 rate, depth, level (0 to 100) |
| 18 | UNI-V | 159-161 rate, depth, level (0 to 100) |
| 19 | SLICER | 162 pattern (0 to 19); 163-166 rate, trigger sens, effect level, direct mix (0 to 100) |
| 20 | VIBRATO | 167-169 rate, depth, level (0 to 100) |
| 21 | RING MOD | 170 mode (0 to 1); 171-173 frequency, effect level, direct mix (0 to 100) |
| 22 | HUMANIZER | 174 mode (0 to 1); 175-176 vowel1, vowel2 (0 to 4); 177-181 sens, rate, depth, manual, level (0 to 100) |
| 23 | CHORUS | 182 xover freq (0 to 16); 183-184 low rate, low depth (0 to 100); 185 low pre delay (0 to 80); 186-188 low level, high rate, high depth (0 to 100); 189 high pre delay (0 to 80); 190-191 high level, direct mix (0 to 100) |
| 24 | AC.GUITAR SIM | 192 high (-50 to 50); 193 body (0 to 100); 194 low (-50 to 50); 195 level (0 to 100) |
| 25 | PHASER 90E | 196 script (0 to 1); 197 speed (0 to 100) |
| 26 | FLANGER 117E | 198-201 manual, width, speed, regen (0 to 100) |
| 27 | WAH 95E | 202-206 pedal position, pedal min, pedal max, effect level, direct mix (0 to 100) |
| 28 | DC-30 | 207 select (0 CHORUS, 1 ECHO); 208-209 input volume, chorus intensity (0 to 100); 210-213 echo repeat rate in ms (40 to 600); 214-216 echo intensity, echo volume, tone (0 to 100); 217 output (0 to 1) |
| 29 | HEAVY OCTAVE | 218-220 1oct level, 2oct level, direct mix (0 to 100) |
| 30 | PEDAL BEND | 221 pitch (-24 to 24); 222-224 pedal position, effect level, direct mix (0 to 100) |

### Values with names

| Setting | Values |
|---|---|
| AMP type | 0 Acoustic, 1 Clean, 2 Pushed, 3 Crunch, 4 Lead, 5 Brown |
| BOOSTER type | 0 MID BOOST, 1 CLEAN BOOST, 2 TREBLE BOOST, 3 CRUNCH OD, 4 NATURAL OD, 5 WARM OD, 6 FAT DS, 7 METAL DS, 8 OCT FUZZ, 9 BLUES DRIVE, 10 OVERDRIVE, 11 T-SCREAM, 12 TURBO OD, 13 DISTORTION, 14 RAT, 15 GUV DS, 16 DST+, 17 METAL ZONE, 18 '60S FUZZ, 19 MUFF FUZZ, 20 HM-2, 21 METAL CORE, 22 CENTA OD |
| DELAY type | 0 DIGITAL, 1 PAN, 2 STEREO, 3 ANALOG, 4 TAPE ECHO, 5 REVERSE, 6 MODULATE, 7 SDE-3000 |
| REVERB type | 0 PLATE, 1 ROOM, 2 HALL, 3 SPRING, 4 MODULATE |
| low cut, Hz | 0 = flat, 1 = 20, 2 = 25, 3 = 31.5, 4 = 40, 5 = 50, 6 = 63, 7 = 80, 8 = 100, 9 = 125, 10 = 160, 11 = 200, 12 = 250, 13 = 315, 14 = 400, 15 = 500, 16 = 630, 17 = 800 |
| high cut, Hz | 0 = 630, 1 = 800, 2 = 1000, 3 = 1250, 4 = 1600, 5 = 2000, 6 = 2500, 7 = 3150, 8 = 4000, 9 = 5000, 10 = 6300, 11 = 8000, 12 = 10000, 13 = 12500, 14 = flat |
| EQ frequency, Hz | 0 = 20, 1 = 25, 2 = 31.5, 3 = 40, 4 = 50, 5 = 63, 6 = 80, 7 = 100, 8 = 125, 9 = 160, 10 = 200, 11 = 250, 12 = 315, 13 = 400, 14 = 500, 15 = 630, 16 = 800, 17 = 1000, 18 = 1250, 19 = 1600, 20 = 2000, 21 = 2500, 22 = 3150, 23 = 4000, 24 = 5000, 25 = 6300, 26 = 8000, 27 = 10000 |
| EQ q | 0 = 0.5, 1 = 1, 2 = 2, 3 = 4, 4 = 8, 5 = 16 |

## What has been checked here

The map against the source code of KS (commit `e289ba5`), setting by setting. Of the 1540 settings in Layout.cs, 1523 are in both, and all 1523 have the same address, size and range. The other 17 are missing from KS: the solo delay, which a KATANA-100 ignores, and the positions of the effect knobs, which can't be written anyway. The sizes of all 80 blocks, the names of amps and effects, the frequencies and the nine orders of the chain are the same as well. Defaults were not part of this, KS doesn't list them.

A KATANA-50 Gen 3 with a BT-DUAL. It says it is model 5 and has channels 1, 2, 5 and 6. Its sound can be read and written as described here, and presets sent that way sound the way they should. Not tried yet: saving into a channel, the messages about knobs and buttons, and USB.

The map against Boss. "Chunky Brown", a factory sound of the Gen 3, put together from its settings with Layout.cs comes out byte for byte the same in all 29 blocks compared, defaults included. Two .tsl files exported from real amps have the same blocks, sizes and order as the ones written here.
