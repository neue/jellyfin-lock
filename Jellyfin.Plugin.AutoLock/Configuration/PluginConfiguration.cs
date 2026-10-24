using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.AutoLock.Configuration;

/// <summary>
/// Which user actions cause the item to be locked.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// Gets or sets a value indicating whether an item is locked after Identify is applied to it.
    /// </summary>
    public bool LockOnIdentify { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether an item is locked after an image is uploaded to it.
    /// </summary>
    public bool LockOnImageUpload { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether an item is locked after a remote image is picked for it.
    /// </summary>
    public bool LockOnRemoteImageDownload { get; set; } = true;
}
