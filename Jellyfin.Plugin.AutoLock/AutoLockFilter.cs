using System;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.AutoLock.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.AutoLock;

/// <summary>
/// Locks an item once the server has finished applying Identify or an image change to it.
/// </summary>
/// <remarks>
/// Item events can't tell an Identify apart from an ordinary refresh, so this watches the
/// requests instead. The lock goes on after the action completes: a locked item skips every
/// remote provider, so locking first would stop Identify from fetching anything.
/// </remarks>
public sealed class AutoLockFilter : IAsyncActionFilter
{
    private static readonly Regex IdentifyPath = new(@"^/Items/RemoteSearch/Apply/(?<id>[^/]+)/?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex ImageUploadPath = new(@"^/Items/(?<id>[^/]+)/Images/[^/]+(?:/\d+)?/?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex RemoteImagePath = new(@"^/Items/(?<id>[^/]+)/RemoteImages/Download/?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private readonly ILibraryManager _libraryManager;
    private readonly ILogger<AutoLockFilter> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="AutoLockFilter"/> class.
    /// </summary>
    /// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface.</param>
    /// <param name="logger">Instance of the <see cref="ILogger{AutoLockFilter}"/> interface.</param>
    public AutoLockFilter(ILibraryManager libraryManager, ILogger<AutoLockFilter> logger)
    {
        _libraryManager = libraryManager;
        _logger = logger;
    }

    private enum Trigger
    {
        Identify,
        ImageUpload,
        RemoteImageDownload
    }

    /// <inheritdoc />
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();
        if (!TryMatch(context.HttpContext.Request, config, out var trigger, out var itemId))
        {
            await next().ConfigureAwait(false);
            return;
        }

        // Identify on a locked item would fetch nothing, so lift the lock for the duration.
        var relock = false;
        if (trigger == Trigger.Identify && await TrySetLockedAsync(itemId, false, trigger).ConfigureAwait(false))
        {
            relock = true;
        }

        var executed = await next().ConfigureAwait(false);

        var succeeded = executed.Exception is null
            && executed.Result is IStatusCodeActionResult { StatusCode: >= 200 and < 300 };
        if (succeeded || relock)
        {
            await TrySetLockedAsync(itemId, true, trigger).ConfigureAwait(false);
        }
    }

    private static bool TryMatch(HttpRequest request, PluginConfiguration config, out Trigger trigger, out Guid itemId)
    {
        trigger = default;
        itemId = Guid.Empty;

        if (!HttpMethods.IsPost(request.Method))
        {
            return false;
        }

        var path = request.Path.Value ?? string.Empty;
        Match match;
        if ((match = IdentifyPath.Match(path)).Success)
        {
            if (!config.LockOnIdentify)
            {
                return false;
            }

            trigger = Trigger.Identify;
        }
        else if ((match = RemoteImagePath.Match(path)).Success)
        {
            if (!config.LockOnRemoteImageDownload)
            {
                return false;
            }

            trigger = Trigger.RemoteImageDownload;
        }
        else if ((match = ImageUploadPath.Match(path)).Success)
        {
            if (!config.LockOnImageUpload)
            {
                return false;
            }

            trigger = Trigger.ImageUpload;
        }
        else
        {
            return false;
        }

        return Guid.TryParse(match.Groups["id"].Value, out itemId);
    }

    // Returns true when the item's lock state was actually changed. Failures are logged and
    // swallowed: the user's own request has already done its job and shouldn't fail over this.
    private async Task<bool> TrySetLockedAsync(Guid itemId, bool locked, Trigger trigger)
    {
        try
        {
            // Look the item up fresh each time; the refresh may have replaced the cached instance.
            var item = _libraryManager.GetItemById(itemId);
            if (item is null || item.IsLocked == locked)
            {
                return false;
            }

            item.IsLocked = locked;
            await item.UpdateToRepositoryAsync(ItemUpdateType.MetadataEdit, CancellationToken.None).ConfigureAwait(false);
            _logger.LogInformation(
                "{Action} \"{Name}\" ({ItemId}) after {Trigger}",
                locked ? "Locked" : "Unlocked for re-identify:",
                item.Name,
                itemId,
                trigger);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not {Action} item {ItemId} after {Trigger}", locked ? "lock" : "unlock", itemId, trigger);
            return false;
        }
    }
}
