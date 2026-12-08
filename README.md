# Audio Output Display — Stream Deck plugin

Shows the current **Windows default output device**, its **volume** and **mute state** on a regular Stream Deck key — no Stream Deck+ dial needed.

![Preview](marketplace/preview-1920x960.png)

## Features

- Device name as Windows shows it, including emoji in device names
- Driver / interface name in smaller text, using the space that's left
- Volume percentage and level bar; red icon and border when muted
- Updates instantly when the default device, volume or mute state changes
- Press the key to mute / unmute (can be turned off in the key settings)
- Works on any Stream Deck model with keys

## Install

Download the latest `.streamDeckPlugin` file from [Releases](../../releases) and double-click it.

Requirements: Windows 10 or 11, Stream Deck software 6.4 or later.

## Build from source

No SDK or Visual Studio needed — it builds with the C# compiler that ships with Windows:

```powershell
.\build.ps1            # build into .\out and package into .\dist
.\build.ps1 -Install   # also install into Stream Deck and restart it
```

## Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org).

Team roles:
- Committers and reviewers: [ccresz](https://github.com/ccresz)
- Approvers: [ccresz](https://github.com/ccresz) (repository owner)

Release binaries are built from this repository by GitHub Actions and signed only after manual approval.

## Privacy

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

(The plugin only talks to the Stream Deck software on your own computer, over a local connection.)

## License

[MIT](LICENSE)
