# Jellyfin Auto Lock

Locks an item ("Lock this item to prevent any changes") as soon as you

- apply **Identify** to it,
- **upload** an image to it, or
- **pick a remote image** for it,

so later refreshes stop overwriting the change.

Built for Jellyfin 12.2 (`net10.0`, `Jellyfin.Controller 12.2.0`).

By neuemodern. Source: <https://github.com/neue/jellyfin-lock>

## Install

1. Stop Jellyfin.
2. Copy the `Auto Lock_1.0.0.0` folder from `dist/` into the server's `plugins` directory
   (Windows: `%ProgramData%\Jellyfin\Server\plugins`, Linux: `/var/lib/jellyfin/plugins`,
   Docker: `<config volume>/plugins`). Keep the folder name; Jellyfin reads the version from it.
3. Start Jellyfin. The plugin shows up under Dashboard > Plugins as "Auto Lock".
4. Check the log for `Locked "<name>" (<id>) after Identify`.

## How it works

Item update events can't tell an Identify from an ordinary refresh, so the plugin adds an MVC
action filter that watches three admin-only endpoints:

| Request | Trigger |
| --- | --- |
| `POST /Items/RemoteSearch/Apply/{id}` | Identify |
| `POST /Items/{id}/Images/{type}[/{index}]` | image upload |
| `POST /Items/{id}/RemoteImages/Download` | remote image chosen |

The filter runs after authorization. Once the action returns a 2xx result, it sets `IsLocked` on
the item and saves it with `ItemUpdateType.MetadataEdit`.

The lock goes on *after* the request. A locked item skips every non-local metadata provider, so
locking first would stop Identify from fetching anything. For the same reason, if you re-identify
an item that is already locked, the plugin unlocks it for the duration of the Identify and locks it
again afterwards (also when the Identify fails).

Each trigger can be switched off on the plugin's settings page.

## Limits

- Only the item you act on is locked, not its seasons or episodes.
- The lock lives in Jellyfin's database. If a file is renamed or moved and Jellyfin recreates the
  item, the lock is gone.
- A lock stops ordinary refreshes. A manual refresh with "Replace all images" still replaces
  images on a locked item.
- Deleting an image does not lock the item.

## Develop

```
dotnet test Jellyfin.Plugin.AutoLock.Tests
dotnet build Jellyfin.Plugin.AutoLock -c Release
```
