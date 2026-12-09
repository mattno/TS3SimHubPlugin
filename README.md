# TeamSpeak 3 SimHub Plugin

[![Build and Test](https://github.com/mattno/TS3SimHubPlugin/actions/workflows/build.yaml/badge.svg?branch=main)](https://github.com/mattno/TS3SimHubPlugin/actions/workflows/build.yaml)

A [SimHub](https://www.simhubdash.com/) plugin that integrates with the TeamSpeak 3 desktop client via the **ClientQuery** interface, exposing real-time voice, channel, and active speaker telemetry to SimHub dashboards, overlays, and alert triggers.

---

## Features

- **Real-Time Telemetry**: Detect who is talking or whispering in your channel, see current channel name with client count, and view active server information directly on your dash or stream overlay.
- **SimHub Properties**: Easy-to-use properties for NCalc expressions, bindings, and dashboard widgets.
- **SimHub Events**: Native event triggers for notifications, LED flashes, or sound effects when joining/leaving channels or connecting/disconnecting.
- **In-App Configuration**: Dedicated WPF settings page inside SimHub to configure the ClientQuery endpoint and API key.

---

## Prerequisites & TeamSpeak 3 Setup

The plugin communicates with the TeamSpeak 3 desktop client through the **ClientQuery** addon. It does not use the TeamSpeak voice port or the TeamSpeak ServerQuery interface.

1. Open **TeamSpeak 3**.
2. Go to **Tools** > **Options** (or press `Alt + P`) > **Add-ons**.
3. Under **Plugins**, locate **ClientQuery** and ensure it is **Enabled**. Install the addon first if it is not listed.
4. Click **Settings** next to ClientQuery.
5. Note or generate an **API Key** (you will need this for the plugin settings).
6. Confirm the ClientQuery listening port. The default port is `25639`, but use the value shown in the ClientQuery settings if it has been changed.

> **Security:** ClientQuery provides local control of the TeamSpeak client. Keep the listener bound to localhost unless remote access is specifically required, and do not share or commit the API key.

---

## Installation

### Release installation

1. Download `TS3.Plugin.dll` and, if you want the bundled dashboard, `TS3.Comms.Overlay.simhubdash` from the GitHub release.
2. Copy `TS3.Plugin.dll` into your SimHub installation folder (e.g., `C:\Program Files (x86)\SimHub` or your custom install directory).
3. Start or restart **SimHub**. If SimHub was running while the DLL was copied, restart it before troubleshooting the connection.
4. In SimHub, navigate to **Settings** > **Plugins** and enable **TeamSpeak 3**.
5. To install the bundled dashboard, import `TS3.Comms.Overlay.simhubdash` from **Dash Studio**.

### Installation from source

For developer builds, set `SIMHUB_INSTALL_PATH` to the SimHub installation directory and build the solution. The local post-build step copies the generated plugin files to that directory. See [`GettingStarted.txt`](GettingStarted.txt) for the Visual Studio and SimHub debug setup.

---

## Configuration

1. In SimHub, open the **TeamSpeak 3** plugin settings tab.
2. Enter the connection details:
    - **ClientQuery endpoint**: `127.0.0.1:25639` (or the host and port of the machine running TS3). Use bracketed notation for IPv6, for example `[::1]:25639`.
   - **API key**: Your TeamSpeak 3 ClientQuery API Key.
3. Click **Save**. The plugin stops the current session, saves the settings, and starts a new connection using the supplied values.

The status indicator in the settings page shows whether the plugin is connected and authenticated. A successful TCP connection does not necessarily mean that the API key was accepted.

---

## Overlay and dashboard usage

The plugin properties are available in SimHub’s property selector under the `TS3SimHubPlugin` category and can be bound to Dash Studio dashboards, stream overlays, text widgets, visibility rules, and NCalc expressions.

Common overlay patterns include:

| Overlay goal | Recommended property or event |
| :--- | :--- |
| Show the current server | `VirtualServer` |
| Show the current channel and client count | `ChannelName` |
| Show everyone in the channel | `ChannelUsers` |
| Show users currently talking | `ActiveSpeakers` |
| Show incoming whispers separately | `ActiveWhispers` |
| Display a temporary join/leave banner | Bind visibility to `IsUserAlertActive` and text to `LastUserAlertText` |
| Trigger an alert, sound, or LED | `OnUserJoined` or `OnUserLeft` |

`ChannelUsers`, `ActiveSpeakers`, and `ActiveWhispers` contain newline-separated names and can be used directly in multiline text widgets. The alert properties are active for approximately four seconds after a join or leave event.

---

## Companion TS3 Comms Overlay

The repository includes a ready-to-import Dash Studio overlay. Release builds package it as `TS3.Comms.Overlay.simhubdash`; source checkouts contain the underlying dashboard files at:

`DashTemplates/TS3 Comms Overlay/TS3 Comms Overlay.djson`

Download `TS3.Comms.Overlay.simhubdash` from the GitHub release and import it directly in **Dash Studio**. The `.simhubdash` file is optional and is not required for the plugin itself.

The overlay is a compact `340 × 360` TeamSpeak 3 panel that displays:

- ClientQuery connection and authentication status.
- The active virtual server and current channel.
- Channel users, active speakers, and incoming whispers.
- Temporary join and leave alerts.

### Installing the overlay

1. Install and enable the TeamSpeak 3 plugin in SimHub.
2. Configure and verify the ClientQuery endpoint and API key as described above.
3. Download `TS3.Comms.Overlay.simhubdash` from the GitHub release, then open **Dash Studio** in SimHub and use its dashboard import option to import the file.
4. Save the imported dashboard and enable it as an overlay in the Dash Studio or overlay settings.
5. Start TeamSpeak 3, join a server and channel, and confirm that the panel is populated.

The overlay is optional; it does not change the plugin configuration or create a separate TeamSpeak connection. It reads the `TS3SimHubPlugin` properties documented below, so the plugin must be connected and authenticated for live server and channel data to appear.

### Customizing the overlay

After importing, use Dash Studio to reposition or resize the panel and adjust its visibility, colors, fonts, or bindings. The connection indicator and status text are already bound to `ClientQueryConnected`, `ClientQueryAuthenticated`, `ClientQueryEndpoint`, and `VirtualServer`. The channel and activity sections use `ChannelName`, `ChannelUsers`, `ActiveSpeakers`, and `ActiveWhispers`; the alert banner uses `IsUserAlertActive` and `LastUserAlertText`.

Keep the original `.djson` file as a backup before making substantial changes. Re-importing the file creates a fresh copy of the bundled layout.

---

## Exposed Properties

The plugin registers the following properties under the `TS3SimHubPlugin` category in SimHub:

| Property | Type | Description |
| :--- | :--- | :--- |
| `ClientQueryHost` | `string` | Configured ClientQuery endpoint including host and port (e.g., `127.0.0.1:25639`). |
| `ClientQueryConnected` | `bool` | `true` if connected to the TS3 ClientQuery socket. |
| `ClientQueryAuthenticated` | `bool` | `true` if successfully authenticated with the ClientQuery API key. |
| `VirtualServer` | `string` | Name and virtual port of the active TeamSpeak virtual server (e.g., `Community Server:9987`). |
| `ChannelName` | `string` | Name of your current channel with participant count (e.g., `Lobby (4 clients)`). |
| `ChannelUsers` | `string` | Newline-separated (`\n`) list of all nicknames in your channel. |
| `ActiveSpeakers` | `string` | Newline-separated (`\n`) list of nicknames currently talking in the channel (excluding incoming whispers). |
| `ActiveWhispers` | `string` | Newline-separated (`\n`) list of nicknames currently whispering to you. |
| `IsUserAlertActive` | `bool` | `true` for 4 seconds when a user joins or leaves your channel, then reverts to `false`. Useful for binding container visibility and animations in Dash Studio. |
| `LastUserAlertText` | `string` | Formatted event banner text (e.g., `"John joined"` or `"John left"`). |
| `LastUserAlertType` | `string` | Event type: `"JOIN"` or `"LEAVE"`. Useful for color-coding join/leave banners. |
| `LastUserAlertName` | `string` | Nickname of the user who joined or left your channel. |

---

## Exposed Events

You can bind SimHub actions, alerts, or LED profiles to these events:

| Event Name | Trigger Condition |
| :--- | :--- |
| `OnUserJoined` | Another user joins your channel. |
| `OnUserLeft` | Another user leaves your channel. |

User-alert properties remain active for approximately four seconds. Multiple join or leave notifications of the same type received during that period are combined into one alert. Event triggers are briefly debounced to avoid repeated notifications during a burst of updates.

---

## Troubleshooting

### The plugin cannot connect

- Confirm that TeamSpeak 3 is running and ClientQuery is enabled.
- Check that the host is normally `127.0.0.1` and that the port matches the ClientQuery settings.
- Do not enter the TeamSpeak voice port or ServerQuery port.
- Check whether another process is already using the configured ClientQuery port.

### The plugin connects but is not authenticated

- Copy the ClientQuery API key again; it is case-sensitive.
- Confirm that the key belongs to the TeamSpeak client and not to a TeamSpeak server query account.
- Save the settings after changing the key.

### Properties are empty

- Join a TeamSpeak server and a channel.
- Verify that the plugin is both connected and authenticated.
- Confirm that the selected channel contains the expected clients. The plugin refreshes channel and voice-state data periodically.

### Building fails because SimHub assemblies are missing

Set `SIMHUB_INSTALL_PATH` to the directory containing `GameReaderCommon.dll`, `SimHub.Plugins.dll`, `SimHub.Logging.dll`, `log4net.dll`, and `Newtonsoft.Json.dll`, then build again. The project copies the generated plugin to that directory after a local build when the path exists.

---

## Building from Source

### Requirements
- Windows with [.NET Framework 4.8](https://dotnet.microsoft.com/download/dotnet-framework/net48)
- [.NET SDK](https://dotnet.microsoft.com/download) or Visual Studio 2022 / MSBuild
- SimHub assemblies available in the SimHub installation directory or the repository's `libs/` directory

### Build Steps
```powershell
# Restore and build the solution
dotnet build TS3.Plugin.sln -c Release
```

For a local build, set the environment variable before running the command, for example:

```powershell
$env:SIMHUB_INSTALL_PATH = "C:\Program Files (x86)\SimHub"
dotnet build TS3.Plugin.sln -c Release
```

The test project can be built with the solution, but tests may require the same referenced assemblies as the plugin project.

---

## License

See the repository license file for the applicable licensing terms.
