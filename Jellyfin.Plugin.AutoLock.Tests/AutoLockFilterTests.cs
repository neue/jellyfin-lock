using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Jellyfin.Plugin.AutoLock.Tests;

public class AutoLockFilterTests
{
    private static readonly Guid ItemId = Guid.Parse("0123456789abcdef0123456789abcdef");
    private static readonly string Id = ItemId.ToString("N");

    private readonly Mock<ILibraryManager> _libraryManager = new();
    private readonly Movie _item = new() { Name = "Test Movie" };
    private readonly List<ItemUpdateType> _updates = [];

    public AutoLockFilterTests()
    {
        _libraryManager.Setup(m => m.GetItemById(ItemId)).Returns(_item);
        _libraryManager
            .Setup(m => m.UpdateItemAsync(It.IsAny<BaseItem>(), It.IsAny<BaseItem>(), It.IsAny<ItemUpdateType>(), It.IsAny<CancellationToken>()))
            .Callback<BaseItem, BaseItem, ItemUpdateType, CancellationToken>((_, _, reason, _) => _updates.Add(reason))
            .Returns(Task.CompletedTask);

        // UpdateToRepositoryAsync reaches the library through this static.
        BaseItem.LibraryManager = _libraryManager.Object;
    }

    [Theory]
    [InlineData("/Items/RemoteSearch/Apply/{0}")]
    [InlineData("/Items/{0}/Images/Primary")]
    [InlineData("/Items/{0}/Images/Backdrop/2")]
    [InlineData("/Items/{0}/RemoteImages/Download")]
    public async Task Locks_after_successful_post(string pathFormat)
    {
        await Run("POST", string.Format(pathFormat, Id), new NoContentResult());

        Assert.True(_item.IsLocked);
        Assert.Equal([ItemUpdateType.MetadataEdit], _updates);
    }

    [Theory]
    [InlineData("POST", "/Items/{0}")]
    [InlineData("POST", "/Items/{0}/Images/Primary/0/Index")]
    [InlineData("POST", "/Items/{0}/Refresh")]
    [InlineData("DELETE", "/Items/{0}/Images/Primary")]
    [InlineData("GET", "/Items/{0}/Images/Primary")]
    [InlineData("POST", "/Items/RemoteSearch/Movie")]
    public async Task Ignores_other_requests(string method, string pathFormat)
    {
        await Run(method, string.Format(pathFormat, Id), new NoContentResult());

        Assert.False(_item.IsLocked);
        Assert.Empty(_updates);
    }

    [Fact]
    public async Task Does_not_lock_when_the_request_failed()
    {
        await Run("POST", $"/Items/RemoteSearch/Apply/{Id}", new NotFoundResult());

        Assert.False(_item.IsLocked);
        Assert.Empty(_updates);
    }

    [Fact]
    public async Task Does_not_lock_when_the_action_threw()
    {
        await Run("POST", $"/Items/{Id}/Images/Primary", result: null, exception: new InvalidOperationException("boom"));

        Assert.False(_item.IsLocked);
        Assert.Empty(_updates);
    }

    [Fact]
    public async Task Unlocks_during_identify_then_locks_again()
    {
        _item.IsLocked = true;
        bool? lockedDuringAction = null;

        await Run("POST", $"/Items/RemoteSearch/Apply/{Id}", new NoContentResult(), onAction: () => lockedDuringAction = _item.IsLocked);

        Assert.False(lockedDuringAction);
        Assert.True(_item.IsLocked);
        Assert.Equal(2, _updates.Count);
    }

    [Fact]
    public async Task Restores_the_lock_when_a_locked_identify_fails()
    {
        _item.IsLocked = true;

        await Run("POST", $"/Items/RemoteSearch/Apply/{Id}", new NotFoundResult());

        Assert.True(_item.IsLocked);
    }

    [Fact]
    public async Task Leaves_a_locked_item_alone_on_image_upload()
    {
        _item.IsLocked = true;

        await Run("POST", $"/Items/{Id}/Images/Primary", new NoContentResult());

        Assert.True(_item.IsLocked);
        Assert.Empty(_updates);
    }

    [Fact]
    public async Task Missing_item_does_not_fail_the_request()
    {
        _libraryManager.Setup(m => m.GetItemById(ItemId)).Returns((BaseItem?)null);

        await Run("POST", $"/Items/RemoteSearch/Apply/{Id}", new NoContentResult());

        Assert.Empty(_updates);
    }

    [Fact]
    public async Task Save_failure_does_not_fail_the_request()
    {
        _libraryManager
            .Setup(m => m.UpdateItemAsync(It.IsAny<BaseItem>(), It.IsAny<BaseItem>(), It.IsAny<ItemUpdateType>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("db is locked"));

        var ex = await Record.ExceptionAsync(() => Run("POST", $"/Items/{Id}/Images/Primary", new NoContentResult()));

        Assert.Null(ex);
    }

    private async Task Run(string method, string path, IActionResult? result, Exception? exception = null, Action? onAction = null)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Method = method;
        httpContext.Request.Path = path;

        var actionContext = new ActionContext(httpContext, new RouteData(), new ActionDescriptor());
        var executing = new ActionExecutingContext(actionContext, [], new Dictionary<string, object?>(), controller: new object());

        Task<ActionExecutedContext> Next()
        {
            onAction?.Invoke();
            return Task.FromResult(new ActionExecutedContext(actionContext, [], new object())
            {
                Result = result,
                Exception = exception
            });
        }

        var filter = new AutoLockFilter(_libraryManager.Object, NullLogger<AutoLockFilter>.Instance);
        await filter.OnActionExecutionAsync(executing, Next);
    }
}
