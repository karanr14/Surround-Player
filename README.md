# Surround Player

A native WinUI 3 music player for Windows with a 3D surround effect for headphones.

**[Download the latest release](https://github.com/karanr14/Surround-Player/releases/latest)**

![Surround Player](./screen1.png)

## Features

- Virtual 7.1 surround for headphones, with Classic and Enhanced engines
- Draggable speakers, 8D rotation, equalizer and detailed sound sliders
- Library with artists, albums, favorites, playlists and search
- Gapless playback, crossfade and volume matching
- Synced lyrics, with online search through [LRCLIB](https://lrclib.net)
- Mini player, media keys and keyboard shortcuts

Use headphones. The surround effect is simulated.

## Requirements

Windows 10 version 2004 or later, 64-bit.

## Build from source

1. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
2. Run `build.bat`.
3. Open `dist\SurroundPlayer.exe`.

## Notes

- The app is not code-signed, so Windows may warn you before it runs.
- Your library is saved in `library.json` beside the app.
- Searching for lyrics sends the song title and artist to lrclib.net.

## Screenshots

![Screen 2](./screen2.png)
![Screen 3](./screen3.png)

## Credits

[NAudio](https://github.com/naudio/NAudio) for audio, [LRCLIB](https://lrclib.net) for lyrics.
