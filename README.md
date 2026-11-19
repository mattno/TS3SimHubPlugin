# TeamSpeak 3 SimHub Plugin

A [SimHub](https://www.simhubdash.com/) plugin that integrates with the TeamSpeak 3 desktop client via the **ClientQuery** interface, exposing real-time voice, channel, and active speaker telemetry to SimHub dashboards, overlays, and alert triggers.

---

## Features

- **Real-Time Telemetry**: Detect who is talking or whispering in your channel, see current channel name with client count, and view active server information directly on your dash or stream overlay.
- **SimHub Properties**: Easy-to-use properties for NCalc expressions, bindings, and dashboard widgets.
- **SimHub Events**: Native event triggers for notifications, LED flashes, or sound effects when joining/leaving channels or connecting/disconnecting.
- **In-App Configuration**: Dedicated WPF settings page inside SimHub to configure host, port, and ClientQuery API key.

---

## Prerequisites & TeamSpeak 3 Setup

The plugin communicates with the local TeamSpeak 3 client using TeamSpeak's built-in **ClientQuery** plugin.

1. Open **TeamSpeak 3**.
2. Go to **Tools** > **Options** (or press `Alt + P`) > **Add-ons**.
3. Under **Plugins**, locate **ClientQuery** and ensure it is **Enabled**.
4. Click **Settings** next to ClientQuery.
5. Note or generate an **API Key** (you will need this for the plugin settings).
   > **Note:** The default ClientQuery port is `25639`.

---

## Installation

1. Download or build `TS3.Plugin.dll`.
2. Copy `TS3.Plugin.dll` into your SimHub installation folder (e.g., `C:\Program Files (x86)\SimHub` or your custom install directory).
3. Start or restart **SimHub**.
4. In SimHub, navigate to **Settings** > **Plugins** and ensure **TeamSpeak 3** is enabled.

---

## Configuration

1. In SimHub, open the **TeamSpeak 3** plugin settings tab.
2. Enter the connection details:
   - **Host**: `127.0.0.1` (or the IP of the machine running TS3).
   - **Port**: `25639` (default TS3 ClientQuery port).
   - **API key**: Your TeamSpeak 3 ClientQuery API Key.
3. Click **Save**. The plugin will automatically connect and authenticate.

---

## Exposed Properties

The plugin registers the following properties under the `TS3SimHubPlugin` category in SimHub:

| Property | Type | Description |
| :--- | :--- | :--- |
| `Host` | `string` | Configured ClientQuery host IP address (e.g., `127.0.0.1`). |
| `Connected` | `bool` | `true` if connected to the TS3 ClientQuery socket. |
| `Authenticated` | `bool` | `true` if successfully authenticated with the ClientQuery API key. |
| `ServerName` | `string` | Name and virtual port of the active TeamSpeak server (e.g., `Community Server:9987`). |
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

---

## Building from Source

### Requirements
- [.NET SDK](https://dotnet.microsoft.com/) (targets `.NET Framework 4.8`)
- Visual Studio 2022 or newer / MSBuild

### Build Steps
```powershell
# Restore & build solution
dotnet build TS3.Plugin.sln -c Release
```

> **Note:** The project references SimHub assemblies (`SimHub.Plugins.dll`, `GameReaderCommon.dll`, etc.). For local builds, define the environment variable `SIMHUB_INSTALL_PATH` pointing to your SimHub installation, or use the pre-packaged reference libraries in the `libs/` folder.
