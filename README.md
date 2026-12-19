# Discord Library Inventory for Jellyfin

A Jellyfin **12.4+** / .NET 10 plugin that keeps your movie and TV-show collection searchable in a Discord channel while shopping.

## Install

1. In Jellyfin, open **Dashboard > Plugins > Repositories** and add:
   - Name: `Discord Library Inventory`
   - URL: `https://raw.githubusercontent.com/millsgtav/jellyfin-library-discord/main/manifest.json`
2. Find **Discord Library Inventory** in the catalog, install it, and restart Jellyfin.
3. Open the plugin settings, enter your Discord channel's webhook URL, and save.
4. In **Dashboard > Scheduled Tasks**, run **Post Discord library inventory** once to populate the channel.

The default trigger is **Sunday at 09:00, server local time**. Edit it in Scheduled Tasks. Future releases appear through the same repository; Jellyfin's plugin update task handles updates. Restart after installing updates.

For manual installation, download the release ZIP and extract its DLL into a dedicated folder under your Jellyfin `plugins` directory, then restart.

## How it works

- Includes all nonvirtual movies and TV series across the server's libraries, **not episodes or seasons**. Finish a library scan before running.
- Alphabetizes each category, includes release years, and deduplicates identical titles/years within each category. Remakes with different years remain separate.
- Posts titles directly in Discord. Each message stays under **2,000 characters**, with inventory counts, a UTC update time, and part numbers.
- Updates existing inventory messages in place; creates additional parts only when needed and deletes surplus parts when the collection shrinks. Manually deleted tracked messages are recreated.
- A small library uses one message. Larger libraries necessarily use multiple messages to display every title directly.
- **Never deletes unrelated channel messages.** A webhook cannot enumerate or purge a channel. Use a dedicated channel, and manually remove any old unrelated posts once.
- Disables mentions, so titles cannot ping users or `@everyone`.
- Saves message IDs atomically after each accepted post in `discord-library-inventory` under Jellyfin's data directory, independent of plugin version/install folders. Keep this folder in server backups: deleting it loses ownership tracking and can leave old posts behind. Changing the webhook uses separate tracking; remove the old webhook's posts manually.
- Honors Discord rate limits with bounded waits and exposes failures through the scheduled task and Jellyfin logs. It does not retry ambiguous network/server failures when creating a post, since that could create duplicates. If a connection fails after Discord accepts a new message but before its ID is received/saved, inspect and remove any untracked post before retrying. Discord offers no atomic transaction with the local state file.
- Refresh is incremental, not a transaction: if a run fails, some parts may show the previous inventory until a successful retry.

### Webhook safety

Create a webhook in **Discord channel settings > Integrations > Webhooks**. Treat its URL as a password. If it has been shared publicly, rotate it before use.

The URL is **not bundled or committed**. Enter it only in Jellyfin settings; Jellyfin stores plugin configuration on disk, so protect your server configuration and backups. Only direct HTTPS `discord.com` / `discordapp.com` webhook URLs are accepted. No Discord bot token is needed.

## Build, test and release

Requires the .NET 10 SDK.

```powershell
dotnet test .\Jellyfin.Plugin.DiscordInventory.Tests --configuration Release
.\build-plugin.ps1
```

The ZIP contains only the plugin DLL; Jellyfin provides its own server dependencies.

To release an update, update the project version, commit, and push a four-part tag such as `v1.0.1.0`. The GitHub Actions release workflow tests, builds, uploads the ZIP, and updates `manifest.json` on `main` with the ZIP's MD5 checksum and Jellyfin ABI. It can also be run manually from Actions with a release tag; existing releases are verified without replacing their ZIP. Repository Actions must be enabled and allowed to write repository contents. If branch protection prevents the catalog update, commit the manifest update manually before announcing the release.

Tests exercise large/empty inventories, title escaping, Unicode splitting, persistent message reuse, surplus deletion, missing posts, partial failures, rate limits, cancellation, and credential-safe errors without contacting Discord.
