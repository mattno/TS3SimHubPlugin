# TeamSpeak 3 SimHub Plugin

A [SimHub](https://www.simhubdash.com/) plugin that integrates with the TeamSpeak 3 desktop client via the **ClientQuery** interface, exposing real-time voice, channel, and active speaker telemetry to SimHub dashboards, overlays, and alert triggers.

---

## Features

- **Real-Time Telemetry**: Detect who is talking in your channel, see current channel name, user count, and your own talk status directly on your dash or stream overlay.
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
| `Connected` | `bool` | `true` if connected to the TS3 ClientQuery socket. |
| `ConnectionStatus` | `string` | Connection description: `"Connected"`, `"Not in a channel"`, or `"Disconnected"`. |
| `IsInChannel` | `bool` | `true` if connected and currently in a voice channel. |
| `MyClientId` | `int` | Your current client ID on the TS3 server (`-1` if disconnected). |
| `ChannelId` | `int` | ID of the current channel (`-1` if none). |
| `ChannelName` | `string` | Name of the channel you are currently in. |
| `ChannelUserCount` | `int` | Number of participants currently in your channel. |
| `ChannelUsers` | `string` | Comma-separated list of all nicknames in your channel. |
| `ActiveSpeakers` | `string` | Comma-separated list of nicknames currently talking in the channel. |
| `AmITalking` | `bool` | `true` when your local microphone is actively transmitting. |

---

## Exposed Events

You can bind SimHub actions, alerts, or LED profiles to these events:

| Event Name | Trigger Condition |
| :--- | :--- |
| `OnConnected` | Plugin successfully connects and establishes a session with TeamSpeak. |
| `OnDisconnected` | Connection to TeamSpeak is closed or lost. |
| `OnChannelJoined` | Local user enters a channel. |
| `OnChannelLeft` | Local user leaves a channel. |
| `OnChannelChanged` | Local user switches to a different channel. |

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
