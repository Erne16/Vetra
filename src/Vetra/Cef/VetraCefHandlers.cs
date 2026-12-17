using CefSharp;
using CefSharp.Enums;
using CefSharp.Handler;
using CefSharp.Structs;

namespace Vetra.Cef;

internal sealed class VetraCefRequestHandler : RequestHandler
{
    private readonly VetraWebCore _core;
    private readonly Action<VetraWebResourceRequestedEventArgs> _onResource;

    public VetraCefRequestHandler(VetraWebCore core, Action<VetraWebResourceRequestedEventArgs> onResource)
    {
        _core = core;
        _onResource = onResource;
    }

    protected override bool OnBeforeBrowse(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IRequest request, bool userGesture, bool isRedirect)
    {
        if (!frame.IsMain) return false;
        var url = request.Url ?? "";
        if (url.StartsWith(VetraWebCore.VirtualOrigin, StringComparison.OrdinalIgnoreCase))
            return false;
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            var scheme = uri.Scheme.ToLowerInvariant();
            if (scheme is "http" or "https") _core.LastNavigationHost = uri.Host;
            // Sayfaya yanlışlıkla dosya bırakılınca sayfa file:/// adresine dönüp form verisini kaybetmesin: dosya yeni sekmede açılır.
            if (scheme == "file" && EnginePolicies.IsAccidentalFileNavigation(url, _core.Source, _core.UserNavigatedRecently))
            {
                _core.RaiseNewWindowRequested(new VetraNewWindowRequestedEventArgs { Uri = url, IsUserInitiated = true, Handled = true });
                return true;
            }
            if (scheme is not ("http" or "https" or "about" or "data" or "blob" or "view-source" or "devtools" or "chrome" or "chrome-extension" or "file"))
            {
                var initiating = _core.Source;
                var ev = new VetraLaunchingExternalUriSchemeEventArgs(url, initiating, allowed =>
                {
                    if (!allowed) return;
                    try
                    {
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
                    }
                    catch { }
                });
                _core.RaiseLaunchingExternal(ev);
                return true; // CEF dahili işlemini durdur; kullanıcı onaylarsa ShellExecute açar
            }
        }

        var args = new VetraNavigationStartingEventArgs
        {
            Uri = url,
            IsUserInitiated = userGesture,
            IsRedirected = isRedirect,
        };
        _core.RaiseNavigationStarting(args);
        return args.Cancel;
    }

    protected override bool GetAuthCredentials(IWebBrowser chromiumWebBrowser, IBrowser browser, string originUrl, bool isProxy, string host, int port, string realm, string scheme, IAuthCallback callback)
    {
        _core.InvokeOnUi(() =>
        {
            try
            {
                var r = VetraAuthPrompt.Ask(_core.OwnerWindow, host, port, realm, isProxy);
                if (r is { } cred) callback.Continue(cred.User, cred.Pass);
                else callback.Cancel();
            }
            catch { try { callback.Cancel(); } catch { } }
        });
        return true;
    }

    protected override bool OnCertificateError(IWebBrowser chromiumWebBrowser, IBrowser browser, CefErrorCode errorCode, string requestUrl, ISslInfo sslInfo, IRequestCallback callback)
    {
        string host;
        try { host = new Uri(requestUrl).Host; } catch { return false; }
        // Yalnızca kullanıcının açmaya çalıştığı sitenin kendisi için sorulur; arka plandaki bozuk sertifikalı istekler sessizce reddedilir.
        if (!string.Equals(host, _core.LastNavigationHost, StringComparison.OrdinalIgnoreCase)) { callback.Continue(false); return true; }
        VetraCertTrust.Decide(_core, host, errorCode, callback);
        return true;
    }

    protected override IResourceRequestHandler GetResourceRequestHandler(
        IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IRequest request,
        bool isNavigation, bool isDownload, string requestInitiator, ref bool disableDefaultHandling)
    {
        return new VetraCefResourceRequestHandler(_core, _onResource);
    }

    protected override void OnRenderProcessTerminated(IWebBrowser chromiumWebBrowser, IBrowser browser, CefTerminationStatus status, int errorCode, string errorMessage)
    {
        _core.RaiseProcessFailed(new VetraProcessFailedEventArgs
        {
            ProcessFailedKind = status == CefTerminationStatus.ProcessWasKilled
                ? VetraProcessFailedKind.RenderProcessUnresponsive
                : VetraProcessFailedKind.RenderProcessExited,
        });
    }
}

internal sealed class VetraCefResourceRequestHandler : ResourceRequestHandler
{
    private readonly VetraWebCore _core;
    private readonly Action<VetraWebResourceRequestedEventArgs> _onResource;

    public VetraCefResourceRequestHandler(VetraWebCore core, Action<VetraWebResourceRequestedEventArgs> onResource)
    {
        _core = core;
        _onResource = onResource;
    }

    protected override IResourceHandler? GetResourceHandler(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IRequest request)
    {
        if (request.Url is { } url &&
            url.StartsWith(VetraWebCore.VirtualOrigin, StringComparison.OrdinalIgnoreCase) &&
            _core.CurrentVirtualHtml is { } html)
        {
            return ResourceHandler.FromString(html, System.Text.Encoding.UTF8, false, "text/html");
        }
        return base.GetResourceHandler(chromiumWebBrowser, browser, frame, request);
    }

    protected override ICookieAccessFilter? GetCookieAccessFilter(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IRequest request)
    {
        var url = request.Url ?? "";
        if (!url.StartsWith(VetraWebCore.VirtualOrigin, StringComparison.OrdinalIgnoreCase) &&
            (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
             url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
        {
            return new VetraCefCookieAccessFilter(_core);
        }
        return base.GetCookieAccessFilter(chromiumWebBrowser, browser, frame, request);
    }

    protected override CefReturnValue OnBeforeResourceLoad(
        IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IRequest request, IRequestCallback callback)
    {
        var rt = MapContext(request.ResourceType);
        // Sadece HTTP/HTTPS kaynakları Vetra süzgecinden geçer (yerel sanal belge hariç).
        var url = request.Url ?? "";
        if (url.StartsWith(VetraWebCore.VirtualOrigin, StringComparison.OrdinalIgnoreCase))
            return CefReturnValue.Continue;
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return CefReturnValue.Continue;

        var initial = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var refVal = request.ReferrerUrl;
        if (!string.IsNullOrEmpty(refVal)) initial["Referer"] = refVal;

        var headers = new VetraRequestHeaders(initial);
        var args = new VetraWebResourceRequestedEventArgs
        {
            Request = new VetraWebResourceRequest { Uri = url, Headers = headers },
            ResourceContext = rt,
        };

        _onResource(args);

        foreach (var kv in headers.Overrides)
        {
            if (string.Equals(kv.Key, "Referer", StringComparison.OrdinalIgnoreCase))
                request.SetReferrer(kv.Value, string.IsNullOrEmpty(kv.Value) ? ReferrerPolicy.NoReferrer : ReferrerPolicy.Origin);
            else
                request.SetHeaderByName(kv.Key, kv.Value, overwrite: true);
        }

        if (args.Response is not null)
            return CefReturnValue.Cancel;

        return CefReturnValue.Continue;
    }

    private static VetraWebResourceContext MapContext(ResourceType rt) => rt switch
    {
        ResourceType.MainFrame or ResourceType.SubFrame => VetraWebResourceContext.Document,
        ResourceType.Stylesheet => VetraWebResourceContext.Stylesheet,
        ResourceType.Image or ResourceType.Favicon => VetraWebResourceContext.Image,
        ResourceType.Media => VetraWebResourceContext.Media,
        ResourceType.FontResource => VetraWebResourceContext.Font,
        ResourceType.Script or ResourceType.Worker or ResourceType.SharedWorker or ResourceType.ServiceWorker => VetraWebResourceContext.Script,
        ResourceType.Xhr => VetraWebResourceContext.XmlHttpRequest,
        ResourceType.Prefetch => VetraWebResourceContext.Fetch,
        ResourceType.Ping => VetraWebResourceContext.Ping,
        _ => VetraWebResourceContext.Other,
    };
}

internal sealed class VetraCefCookieAccessFilter : CookieAccessFilter
{
    private readonly VetraWebCore _core;

    public VetraCefCookieAccessFilter(VetraWebCore core) => _core = core;

    protected override bool CanSendCookie(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IRequest request, CefSharp.Cookie cookie)
        => !IsBlocked(browser, request);

    protected override bool CanSaveCookie(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IRequest request, IResponse response, CefSharp.Cookie cookie)
        => !IsBlocked(browser, request);

    private bool IsBlocked(IBrowser? browser, IRequest request)
    {
        if (request.ResourceType == ResourceType.MainFrame) return false;
        if (!Uri.TryCreate(request.Url, UriKind.Absolute, out var reqUri)) return false;

        string? pageHost = null;
        string? mainUrl = null;
        try { mainUrl = browser?.MainFrame?.Url; } catch { }
        if (!string.IsNullOrEmpty(mainUrl) &&
            !mainUrl.StartsWith(VetraWebCore.VirtualOrigin, StringComparison.OrdinalIgnoreCase) &&
            Uri.TryCreate(mainUrl, UriKind.Absolute, out var mainUri) &&
            (mainUri.Scheme == "http" || mainUri.Scheme == "https"))
        {
            pageHost = mainUri.Host;
        }
        else if (Uri.TryCreate(_core.Source, UriKind.Absolute, out var srcUri) &&
                 !_core.Source.StartsWith(VetraWebCore.VirtualOrigin, StringComparison.OrdinalIgnoreCase) &&
                 (srcUri.Scheme == "http" || srcUri.Scheme == "https"))
        {
            pageHost = srcUri.Host;
        }

        if (string.IsNullOrEmpty(pageHost)) return false;

        return VetraProfile.ShouldBlockThirdPartyCookie(
            _core.Profile.PreferredTrackingPreventionLevel,
            pageHost,
            reqUri.Host,
            AppState.Settings);
    }
}

internal sealed class VetraCefDisplayHandler : DisplayHandler
{
    private readonly VetraWebCore _core;
    public VetraCefDisplayHandler(VetraWebCore core) => _core = core;

    protected override void OnAddressChanged(IWebBrowser chromiumWebBrowser, AddressChangedEventArgs addressChangedArgs)
    {
        if (addressChangedArgs.Browser?.IsPopup == true) return; // açılır giriş penceresi sekmenin adresini değiştirmesin
        _core.UpdateSourceFromEngine(addressChangedArgs.Address ?? "");
    }

    protected override void OnStatusMessage(IWebBrowser chromiumWebBrowser, StatusMessageEventArgs statusMessageArgs)
    {
        if (statusMessageArgs.Browser?.IsPopup == true) return;
        _core.RaiseStatusMessage(statusMessageArgs.Value ?? "");
    }

    protected override void OnTitleChanged(IWebBrowser chromiumWebBrowser, TitleChangedEventArgs titleChangedArgs)
        => _core.UpdateTitleFromEngine(titleChangedArgs.Title ?? "");

    protected override void OnFaviconUrlChange(IWebBrowser chromiumWebBrowser, IBrowser browser, IList<string> urls)
        => _core.UpdateFaviconFromEngine(EnginePolicies.PickFavicon(urls, _core.Source) ?? "");

    protected override void OnFullscreenModeChange(IWebBrowser chromiumWebBrowser, IBrowser browser, bool fullscreen)
        => _core.UpdateFullscreenFromEngine(fullscreen);
}

internal sealed class VetraCefLifeSpanHandler : LifeSpanHandler
{
    private readonly VetraWebCore _core;
    public VetraCefLifeSpanHandler(VetraWebCore core) => _core = core;

    protected override bool OnBeforePopup(
        IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame,
        string targetUrl, string targetFrameName, WindowOpenDisposition targetDisposition,
        bool userGesture, IPopupFeatures popupFeatures, IWindowInfo windowInfo,
        IBrowserSettings browserSettings, ref bool noJavascriptAccess, out IWebBrowser? newBrowser)
    {
        newBrowser = null;
        // "Google/GitHub ile giriş" gibi açılır pencereler window.opener ister: bilinen kimlik sağlayıcılar için gerçek açılır pencere bırakılır.
        if (userGesture && targetDisposition == WindowOpenDisposition.NewPopup && EnginePolicies.KeepsOpener(targetUrl))
            return false;
        var args = new VetraNewWindowRequestedEventArgs
        {
            Uri = targetUrl ?? "",
            IsUserInitiated = userGesture,
            IsBackground = targetDisposition == WindowOpenDisposition.NewBackgroundTab,
            Handled = true,
        };
        _core.RaiseNewWindowRequested(args);
        return true; // Vetra her zaman sekmeleri kendi pencere yöneticisinde açar
    }
}

internal sealed class VetraCefLoadHandler : LoadHandler
{
    private readonly VetraWebCore _core;
    public VetraCefLoadHandler(VetraWebCore core) => _core = core;

    protected override void OnFrameLoadStart(IWebBrowser chromiumWebBrowser, FrameLoadStartEventArgs frameLoadStartArgs)
    {
        if (!frameLoadStartArgs.Frame.IsMain || frameLoadStartArgs.Browser?.IsPopup == true) return;
        _core.RaiseContentLoading(new VetraContentLoadingEventArgs { IsErrorPage = false });
    }

    protected override void OnFrameLoadEnd(IWebBrowser chromiumWebBrowser, FrameLoadEndEventArgs frameLoadEndArgs)
    {
        if (!frameLoadEndArgs.Frame.IsMain || frameLoadEndArgs.Browser?.IsPopup == true) return;
        _core.RaiseNavigationCompleted(new VetraNavigationCompletedEventArgs
        {
            IsSuccess = true,
            WebErrorStatus = VetraWebErrorStatus.Unknown,
        });
    }

    protected override void OnLoadError(IWebBrowser chromiumWebBrowser, LoadErrorEventArgs loadErrorArgs)
    {
        if (!loadErrorArgs.Frame.IsMain || loadErrorArgs.Browser?.IsPopup == true) return;
        var status = loadErrorArgs.ErrorCode switch
        {
            CefErrorCode.Aborted => VetraWebErrorStatus.OperationCanceled,
            CefErrorCode.ConnectionAborted => VetraWebErrorStatus.ConnectionAborted,
            CefErrorCode.ConnectionReset => VetraWebErrorStatus.ConnectionReset,
            CefErrorCode.NameNotResolved => VetraWebErrorStatus.HostNameNotResolved,
            CefErrorCode.TimedOut => VetraWebErrorStatus.TimedOut,
            _ => VetraWebErrorStatus.Unknown,
        };
        _core.RaiseNavigationCompleted(new VetraNavigationCompletedEventArgs
        {
            IsSuccess = false,
            WebErrorStatus = status,
        });
    }

    protected override void OnLoadingStateChange(IWebBrowser chromiumWebBrowser, LoadingStateChangedEventArgs loadingStateChangedArgs)
        => _core.UpdateHistoryStateFromEngine(loadingStateChangedArgs.CanGoBack, loadingStateChangedArgs.CanGoForward);
}

internal sealed class VetraCefDownloadHandler : DownloadHandler
{
    private readonly VetraWebCore _core;
    private readonly Dictionary<int, (VetraDownloadOperation Op, VetraDownloadStartingEventArgs Args)> _active = new();

    public VetraCefDownloadHandler(VetraWebCore core) => _core = core;

    protected override bool OnBeforeDownload(IWebBrowser chromiumWebBrowser, IBrowser browser, CefSharp.DownloadItem downloadItem, IBeforeDownloadCallback callback)
    {
        var suggested = string.IsNullOrWhiteSpace(downloadItem.SuggestedFileName) ? "download" : downloadItem.SuggestedFileName;
        var defaultPath = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", suggested);

        var op = new VetraDownloadOperation
        {
            Uri = downloadItem.Url ?? "",
            MimeType = downloadItem.MimeType ?? "",
            ResultFilePath = defaultPath,
        };

        VetraDownloadStartingEventArgs? args = null;
        void Finish()
        {
            if (args is null) return;
            op.ResultFilePath = args.ResultFilePath;
            if (args.Cancel) { _active.Remove(downloadItem.Id); callback.Dispose(); return; }
            callback.Continue(args.ResultFilePath, showDialog: false);
        }

        args = new VetraDownloadStartingEventArgs(op, Finish);
        _active[downloadItem.Id] = (op, args);

        _core.InvokeOnUi(() =>
        {
            _core.RaiseDownloadStarting(args);
            if (!args.HasDeferral) Finish();
        });
        return true;
    }

    protected override void OnDownloadUpdated(IWebBrowser chromiumWebBrowser, IBrowser browser, CefSharp.DownloadItem downloadItem, IDownloadItemCallback callback)
    {
        if (!_active.TryGetValue(downloadItem.Id, out var pair)) return;
        if (pair.Args.Cancel)
        {
            callback.Cancel();
            _active.Remove(downloadItem.Id);
            return;
        }
        _core.InvokeOnUi(() => pair.Op.Update(downloadItem, callback));
        // Bitti, iptal edildi ya da bağlantı koptu (artık sürmüyor): kaydı bırak.
        if (downloadItem.IsComplete || downloadItem.IsCancelled || !downloadItem.IsInProgress)
            _active.Remove(downloadItem.Id);
    }
}

internal sealed class VetraCefContextMenuHandler : ContextMenuHandler
{
    private readonly VetraWebCore _core;
    private readonly Dictionary<int, VetraContextMenuItem> _customCommands = new();

    public VetraCefContextMenuHandler(VetraWebCore core) => _core = core;

    protected override void OnBeforeContextMenu(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IContextMenuParams parameters, IMenuModel model)
    {
        _customCommands.Clear();
        var kind = !string.IsNullOrWhiteSpace(parameters.SelectionText) ? VetraContextMenuTargetKind.Selection
            : !string.IsNullOrWhiteSpace(parameters.LinkUrl) ? VetraContextMenuTargetKind.Link
            : parameters.HasImageContents ? VetraContextMenuTargetKind.Image
            : VetraContextMenuTargetKind.Page;

        var args = new VetraContextMenuRequestedEventArgs
        {
            ContextMenuTarget = new VetraContextMenuTarget
            {
                Kind = kind,
                HasLinkUri = !string.IsNullOrWhiteSpace(parameters.LinkUrl),
                LinkUri = parameters.LinkUrl ?? "",
                HasSelection = !string.IsNullOrWhiteSpace(parameters.SelectionText),
                SelectionText = parameters.SelectionText ?? "",
                PageUri = parameters.PageUrl ?? _core.Source,
                SourceUri = parameters.SourceUrl ?? "",
            }
        };

        _core.InvokeOnUiSync(() => _core.RaiseContextMenuRequested(args));

        if (args.MenuItems.Count == 0) return;

        var idx = 0;
        var nextCmd = (int)CefMenuCommand.CustomFirst;
        foreach (var item in args.MenuItems)
        {
            if (item.Kind == VetraContextMenuItemKind.Separator)
            {
                model.InsertSeparatorAt(idx++);
            }
            else if (nextCmd <= (int)CefMenuCommand.CustomLast)
            {
                var cmd = (CefMenuCommand)nextCmd++;
                _customCommands[(int)cmd] = item;
                model.InsertItemAt(idx++, cmd, item.Label);
            }
        }
    }

    protected override bool OnContextMenuCommand(IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, IContextMenuParams parameters, CefMenuCommand commandId, CefEventFlags eventFlags)
    {
        if (_customCommands.TryGetValue((int)commandId, out var item))
        {
            item.RaiseSelected();
            return true;
        }
        return false;
    }
}

internal sealed class VetraCefPermissionHandler : PermissionHandler
{
    private readonly VetraWebCore _core;
    public VetraCefPermissionHandler(VetraWebCore core) => _core = core;

    /// <summary>Kararı sorar: kayıtlı ayar (izin ver / engelle) hemen uygulanır; "sor" ise Vetra bilgi çubuğunda kullanıcıya sorulur ve karar gelince done çağrılır.</summary>
    private void Decide(string origin, VetraPermissionKind kind, Action<VetraPermissionState> done)
    {
        var args = new VetraPermissionRequestedEventArgs { Uri = origin ?? "", PermissionKind = kind };
        args.SetCompletion(done);
        _core.InvokeOnUiSync(() => _core.RaisePermissionRequested(args));
        if (!args.Deferred) done(args.State);
    }

    protected override bool OnRequestMediaAccessPermission(
        IWebBrowser chromiumWebBrowser, IBrowser browser, IFrame frame, string requestingOrigin,
        MediaAccessPermissionType requestedPermissions, IMediaAccessCallback callback)
    {
        var wantsVideo = requestedPermissions.HasFlag(MediaAccessPermissionType.VideoCapture);
        var wantsAudio = requestedPermissions.HasFlag(MediaAccessPermissionType.AudioCapture);
        if (!wantsVideo && !wantsAudio) return false; // ekran paylaşımı vb.: motorun varsayılanı

        // Kamera + mikrofon birlikte isteniyorsa ikisinin de engel ayarı gözetilir.
        if (wantsVideo && wantsAudio)
        {
            var probe = new VetraPermissionRequestedEventArgs { Uri = requestingOrigin ?? "", PermissionKind = VetraPermissionKind.Microphone, ProbeOnly = true };
            _core.InvokeOnUiSync(() => _core.RaisePermissionRequested(probe));
            if (probe.State == VetraPermissionState.Deny) { callback.Cancel(); return true; }
        }

        Decide(requestingOrigin ?? "", wantsVideo ? VetraPermissionKind.Camera : VetraPermissionKind.Microphone, state =>
        {
            try
            {
                if (state == VetraPermissionState.Allow) callback.Continue(requestedPermissions);
                else callback.Cancel();
            }
            catch { }
        });
        return true;
    }

    protected override bool OnShowPermissionPrompt(
        IWebBrowser chromiumWebBrowser, IBrowser browser, ulong promptId, string requestingOrigin,
        PermissionRequestType requestedPermissions, IPermissionPromptCallback callback)
    {
        var s = requestedPermissions.ToString();
        var kind = s.Contains("Geolocation", StringComparison.OrdinalIgnoreCase) ? VetraPermissionKind.Geolocation
            : s.Contains("Notification", StringComparison.OrdinalIgnoreCase) ? VetraPermissionKind.Notifications
            : VetraPermissionKind.Other;
        if (kind == VetraPermissionKind.Other) return false; // panoya okuma vb.: motorun varsayılanı

        Decide(requestingOrigin ?? "", kind, state =>
        {
            try { callback.Continue(state == VetraPermissionState.Allow ? PermissionRequestResult.Accept : PermissionRequestResult.Deny); } catch { }
        });
        return true;
    }
}

internal sealed class VetraCefFindHandler : FindHandler
{
    private readonly VetraFind _find;
    public VetraCefFindHandler(VetraFind find) => _find = find;

    protected override void OnFindResult(IWebBrowser chromiumWebBrowser, IBrowser browser, int identifier, int count, Rect selectionRect, int activeMatchOrdinal, bool finalUpdate)
        => _find.UpdateResult(count, activeMatchOrdinal, finalUpdate);
}
