<p align="center">
  <img src="docs/icon.png" width="128" alt="Barline">
</p>

<h1 align="center">Barline-improved</h1>

<p align="center">
  <b>A now-playing widget for the Windows 11 taskbar.</b><br>
  Barline displays album art, track information, a live audio visualizer, and synchronized lyrics directly on the taskbar.
</p>

<p align="center">
  <a href="https://github.com/Pedro-Brito-09/Barline-improved/actions/workflows/ci.yml"><img src="https://github.com/Pedro-Brito-09/Barline-improved/actions/workflows/ci.yml/badge.svg" alt="CI"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-GPLv3-blue.svg" alt="License: GPL v3"></a>
</p>

<!--
  The cid is Microsoft's own campaign tag, and the only thing that tells the
  acquisitions report which badge someone came from. The two badges in this file
  carry different ones on purpose. Web link rather than ms-windows-store://,
  because GitHub strips schemes it does not recognize and the badge would stop
  being a link; on Windows the web link opens the Store app anyway.
-->
> [!NOTE]
> **This is a fork.** Barline-improved is a modified version of
> [Barline](https://github.com/madeitdisfar/Barline) by Minjun Kim, changed in 2026 by
> [Pedro-Brito-09](https://github.com/Pedro-Brito-09). It is not affiliated with the
> original, and the Microsoft Store listing and website belong to the original app,
> not this fork. Like the original, it is licensed under the [GPL-3.0](LICENSE).

## What's different in this fork

**Lyrics**
- Fixed: LRCLIB's word-timed lyrics were split into one word per line. Lines now stay
  whole and use LRCLIB's real per-word timing.
- Word-by-word highlighting in the widget as well as the panel, lit as each word starts,
  with lines switching early enough to be on screen when they begin.
- Line transitions: out-then-in, crossfade, or slide-and-blur, with a configurable length.
- Shrink to fit, wrapping onto two or more lines, and an option to prefer two balanced lines.
- Text and glow colors from the album art, and a glow that pulses with the bass.
- A timing offset to correct for player or Bluetooth delay.
- Fixed: lyrics no longer get chopped at the top and bottom, and the edge fade only
  applies when the visible text overflows.

**Visualizer**
- Spectrum math adapted from [FluentFlyout](https://github.com/unchihugo/FluentFlyout)
  (GPL-3.0), plus auto-levelling and an adjustable contrast so many bars don't sit at one
  height.
- 1 to 64 bars with pixel width and spacing, height, corner radius, opacity, and growth
  up, down or from the center.
- Placement: fixed, right after the text, or behind the whole widget (anchored left,
  center or right, pinned to the taskbar edge, optionally sized to the text).

**Widget**
- A floating idle animation, a glow around the title and the cover, and play controls
  that can sit after the text in the album art's color.
- Fixed: the Settings window now re-reads "Start with Windows" each time it comes to
  the front, so the switch can't show a stale state.

**Taskbar effect**
- An effect across every taskbar, under the widget, that clicks pass straight through:
  a night sky that drifts with the music, or a beat effect.
- The beat effect flashes the taskbar on the kick, sends shockwaves and sparks out from
  the widget, flies streaks of light past on the hi-hats and glows the spectrum up from
  the bottom edge. Flashes are held to three a second.

Different defaults from the original: lyrics are on, and the widget starts on the
look above. See [PRIVACY.md](PRIVACY.md) for what turning lyrics on sends.

---

<p align="center">
  <img src="docs/main-screenshot.png" width="840" alt="Barline on the Windows 11 taskbar">
</p>

It is designed to integrate seamlessly into the Windows environment. It paints
no background of its own, so the taskbar's real Mica material shows through automatically. It always matches your theme, accent color, transparency, and wallpapers without imitation.

<p align="center">
  <img src="docs/screenshot.png" width="560" alt="Now playing on the taskbar"><br>
  <sub>Now playing</sub>
  <br><br>
  <img src="docs/screenshot-2.png" width="560" alt="Transport controls on hover"><br>
  <sub>Hover for transport controls</sub>
</p>

## Features

### Seamless taskbar widget 🎵

- Displays album art, title, and artist directly on the taskbar.
- Fixed layout that remains consistent as songs change.
- Follows taskbar position, DPI, and auto-hide behavior.
- Sits at the free end: the left of a centered taskbar, beside the clock on a
  left-aligned one.
- Pick which display it sits on, on a desk with a taskbar on more than one.

### Live audio visualizer 📊

- Driven by real WASAPI loopback audio, not a pre-rendered animation.
- Choose the number of bars.
- Bar colors can follow Windows accent, album artwork or custom colors of your choice.

### Synchronized lyrics 🎤

- Floating lyrics panel or inline display.
- Synchronized lyrics from LRCLIB.
- Word-by-word highlighting on any synced track.
- Import local `.lrc` files for any track.

### Highly customizable 🎨

- Font, size, weight, color, effects, background and corner radius, and more.
- Save and import appearance presets.
- Changes apply instantly.

### Works everywhere 🎧

Supports any player that integrates with Windows Media Controls, including:

- Spotify
- Apple Music
- Chromium-based browsers
- ...and many others

### Privacy first 🔒

- No telemetry in the app.
- No accounts.
- No lyrics lookups unless you enable them. The Store build also asks Windows whether
  you own the add-on and whether an update is waiting.

The Store build is distributed by Microsoft, which reports aggregate install and crash
counts to the developer. Barline neither performs nor controls that; see
[PRIVACY.md](PRIVACY.md).

## Install

Requires **Windows 11**.

**Microsoft Store** is the recommended way to install Barline. It installs in one
click, updates itself, and removes cleanly. The app is free, and a single optional
purchase unlocks some extra customization.

Because Barline runs from sign-in until shutdown, an update the Store has downloaded
cannot replace it while it is running. So it says when one is waiting, with a dot on the
notification-area icon and a card in **Settings** that installs it and starts Barline
again.

<p>
  <a href="https://apps.microsoft.com/detail/9MVWJBV9SBC4?cid=readme-install">
    <img src="https://get.microsoft.com/images/en-us%20dark.svg" alt="Download from the Microsoft Store" height="52">
  </a>
</p>

Developers, contributors, and anyone who would rather compile it can **build it
yourself** from the source. It gives you the same application with every feature
enabled. It needs the .NET SDK installed; read [CONTRIBUTING.md](CONTRIBUTING.md) for
the steps.

See [Keeping Barline Going](#keeping-barline-going) for more information.

The first launch explains the rest, including this, which only matters if Windows is
still showing its own button in the same corner:

> **Settings → Personalization → Taskbar → Taskbar items → Widgets: Off**

Note that the widget hides itself while nothing is playing, so a quiet machine looks
exactly as it did before. Start a track and it appears.

Right-click the widget for **Settings**, **Show visualizer**, **Show lyrics**, **Restart
visualizer**, **Restart Barline** and **Exit**. The same menu is on the notification-area
icon, which is where to reach it while the widget is hidden.

## Lyrics

Lyrics are disabled by default because looking up a track sends its title and artist to [LRCLIB](https://lrclib.net). Turn it on under **Lyrics → Show lyrics**, or from the right-click menu once you have.

They go either in a **floating panel** above the taskbar, which you can move, resize
and give a look of your own:

<table>
<tr>
<td width="50%" align="center"><img src="docs/lyrics-panel.png" alt="Example 1"></td>
<td width="50%" align="center"><img src="docs/lyrics-panel-2.png" alt="Example 2"></td>
</tr>
</table>

Or **inside the widget**, replacing the title until you hover it:

<p align="center">
  <img src="docs/lyrics-inline.png" width="560" alt="Lyrics inside the widget">
</p>

The panel passes clicks straight through, hides for fullscreen apps, and slides away
with auto-hide.

Word-level timing is estimated from syllable count, including for Hangul, kana and CJK,
which are counted per character rather than by vowel groups.

Got better timings? Use **Import for this track…** in settings, or drop an `.lrc` file
into the lyrics folder yourself. **Open folder** beside the button gets you there. A
file always takes priority over the network, and clearing the cache never touches it.

## Settings

<p align="center">
  <img src="docs/settings.png" width="520" alt="The settings window">
</p>

Everything applies immediately. There is no OK button, and the widget is on screen the
whole time, so every change is previewed where it counts.

Bar color follows your **accent**, the **album art** (crossfading as tracks change),
or a color you choose. Bar colors automatically adjust to maintain a minimum 3:1 contrast ratio against the taskbar, ensuring the visualizer remains visible regardless of album artwork. The settings window shows the color that will actually be drawn.

Lyric styles are saved as **preset files**. Seven built-in presets ship with the app,
four of which need Barline Plus because they glow; the other three are always there.
Drop one someone sends you into the presets folder and it appears in the list. Use
**Open folder** next to the preset picker to get there, since the location differs
between the portable and Microsoft Store builds.

**About** at the bottom of the page shows the version and which build it is, and opens
the license, the third-party notices and the data folder. That is the only route to any
of them in the Store build, whose install folder Windows will not let you browse.

## Keeping Barline Going

Barline is free and open source. The Microsoft Store is the easiest way to install it
and keep it updated automatically. A one-time Barline Plus purchase unlocks additional
customization and helps fund continued development.

The complete source code is on GitHub for anyone who wants to build, modify, study, or
contribute to Barline.

Buying it is never required, but it is a great support for the development of the
project. Thank you for your support!

## Known limitations

- **One taskbar at a time.** You choose which display Barline appears on, but it
  appears on that one alone rather than on every taskbar at once.
- **A left-aligned taskbar can still fill up.** Barline moves to the far end, beside
  the clock, when your taskbar buttons are aligned left. Open enough windows and the
  buttons grow far enough right to reach it, since Windows decides when to collapse
  them without knowing Barline is there.
- **The visualizer hears everything**, not just the media session on display, so other
  system audio moves the bars.
- **Click-to-focus is best-effort.** Windows identifies media sessions in a way that
  does not always map back to a window it will agree to activate.
- **A build of your own is unsigned**, so SmartScreen will warn the first time you run
  it. The Store build is signed by Microsoft and does not.

## Documentation

- **[📖 Design notes](docs/design.md)**
- **[🤝 Contributing](CONTRIBUTING.md)**
- **[🔒 Privacy](PRIVACY.md)**

## License

Licensed under [GPL-3.0-or-later](LICENSE).

Third-party component licenses are available in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Both files ship beside the executable in every build, and **Settings → About** opens
them without leaving the app.
