# Skins

A skin changes how UGCC-PC looks and sounds: the menus' colours, fonts,
background and logo; the marks' colours, size, outline and pictures; the
hit effects' pictures; the hit sounds. It is a folder with a text file and,
if you like, pictures and sounds. Everything a skin leaves out keeps
UGCC's built-in look, so a skin can be as small as one line.

## Making one

1. Options -> Display -> **Write the built-in skin out as a template**. This
   writes a folder called "My skin" into the Skins folder beside
   UGCC-PC.exe (or into UGCC-PC's own data folder when that one cannot be
   written): `skin.ini` with every setting at its built-in value, the
   built-in pictures and sounds, and a README.
2. Edit what you want to change. Delete what you do not: a skin that only
   changes three colours can be a `skin.ini` of three lines.
3. Options -> Display -> **Skin**: pick it. The folder's name is the skin's
   name. Changes show the next time the skin is picked (or UGCC starts).

Options -> Display -> **Open the skins folder** opens the folder. A skin
can be shared by zipping its folder; to install one, unzip it into the
Skins folder.

## skin.ini

```ini
[General]
Name = Night
Author = you

[Menu]
PageTop = 202838          ; the page's gradient, top
PageBottom = 101820
HeaderLeft = 3060FF

[Notes]
NoteScale = 1.2           ; the marks' size (1 = the arcade's)
Slide = 30FF60            ; SLIDE marks green
Outline = false           ; no dark rim round the marks

[Effects]
EffectScale = 0.9

[Sounds]
SoundVolume = 0.8
```

* Sections: `[Menu]` (every screen outside a play), `[Hud]` (the play's
  text, gauge and judgements), `[Notes]` (marks, bands, rail, rider),
  `[Effects]` (the hit effects' size and opacity, the MISS puff, the
  sparks), `[Fonts]`, `[Sounds]`. The template lists every key with a
  comment saying what it colours or does.
* Colours: `RRGGBB` or `RRGGBBAA` in hex (AA is the opacity: FF solid, 80
  half), or `r, g, b` / `r, g, b, a` in 0..255.
* Numbers: `0.875`. Switches: `true` / `false`.
* Fonts: font names installed on the computer, comma-separated: the first
  one found is used, the rest fill in missing characters (Japanese ...).
* Lines starting with `;` or `#` are comments, and so is anything after
  ` ;` on a line.

## Pictures

PNG with transparency. A skin's picture replaces the built-in one of the
same name; missing ones stay built-in.

**Marks** (`notes/`, square, any size; drawn in white and greys they are
coloured by their `[Notes]` colour -- set that colour to `FFFFFF` to keep
the picture's own):

| file | | file | |
|---|---|---|---|
| `hit.png` | HIT | `critical.png` | CRITICAL |
| `slide.png` | SLIDE | `slide_hold.png` | SLIDE HOLD |
| `hold.png` | HOLD | `dual_hold.png` | DUAL HOLD |
| `scratch.png` | SCRATCH | `end.png` | the end of a HOLD's or SCRATCH's run |
| `beat.png` | BEAT | `multi.png` | a multi-hit |
| `chevron.png` | one arrow of a slide's trail (pointing right) | `ring.png` | the approach ring |
| `glow.png` | soft glows | `rider.png` | the rider |
| `disc.png` | discs | `crosshair.png` | crosshairs |

**Hit effects** (`effects/`, each a strip of 4 frames side by side, left to
right, square frames; drawn in their own colours). They are used when
Options -> Display -> Hit effects is set to *the skin's*; with *the game's
pictures* each song shows its own effect skin from the game's files
([hit-effects.md](hit-effects.md)). Which effect a mark plays, and whether
it plays one, is the chart's choice.

| file | |
|---|---|
| `rings.png` | the burst most marks ask for |
| `big_rings.png` | the big burst (mostly CRITICALs) |
| `gear.png`, `dots.png` | the other two bursts |
| `hold_spark.png` | the sparkles a held HOLD throws back |
| `scratch_spark.png`, `beat_spark.png` | a SCRATCH's and a BEAT's sparks |
| `streak.png` | a streak a few charts ask for |
| `miss.png` | the grey puff where a mark was missed |
| `flare_great.png`, `flare_cool.png`, `flare_good.png`, `flare_miss.png` | the flare at the rider on each judgement (one picture each, square) |

**Menus** (`menu/`): `background.png` (the menus' page, scaled to cover the
screen, in place of the pink page), `logo.png` (the title screen's name, in
place of UGCC).

## Sounds

WAV files (8/16/24/32-bit or float, any rate; stereo is mixed to mono) in
`sounds/`, used when Options -> Audio -> Hit sounds is set to *the skin's*
(on the arcade's data they play with the song's own hit track, muted with
it by a miss):

| file | | file | |
|---|---|---|---|
| `hit.wav` | a HIT | `critical.wav` | a CRITICAL |
| `slide.wav` | a SLIDE | `dual_slide.wav` | a DUAL SLIDE |
| `adlib.wav` | an AD-LIB (only when it is hit) | `beat.wav` | each tick of a BEAT run |
| `hold.wav` | a HOLD's run | `slide_hold.wav` | a SLIDE HOLD's run |
| `dual_hold.wav` | a DUAL HOLD's run | `scratch.wav` | a SCRATCH's run |

The runs' sounds loop for as long as the mark is held (the template's are
two-second loops). `[Sounds] SoundVolume` scales them all. Hit sounds can
also come as a **sound pack** of their own, with an icon, picked apart from
the skin ([sound-packs.md](sound-packs.md)).

## Where skins are looked for

1. `Skins/` beside UGCC-PC.exe;
2. `Skins/` in UGCC-PC's data folder (`%USERPROFILE%\AppData\LocalLow\UGCC\UGCC-PC\Skins`
   on Windows, `~/.config/unity3d/UGCC/UGCC-PC/Skins` on Linux).

A folder is a skin when it holds a `skin.ini`. The code: `Skin.cs` (finding,
reading, writing the template), `Theme.cs` (every key and its built-in
value), `NoteArt.cs`, `FxArt.cs`, `SynthHits.cs`, `Ui.cs`.
