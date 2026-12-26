using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace sutty.Platform.Mac.WebKit;

/// <summary>
/// A locked-down WKWebView that shows one packaged page. Files come from a fixed list in memory
/// through a private URL scheme, every other navigation is refused, and nothing is stored on
/// disk. Use it on the main thread only.
/// </summary>
public sealed unsafe class MacWebView : IDisposable
{
    private const string Scheme = "sutty-terminal";
    private const string Origin = Scheme + "://local/";
    private const string HandlerName = "sutty";
    private const nint UserScriptAtDocumentStart = 0;
    private const nint NavigationCancel = 0;
    private const nint NavigationAllow = 1;
    private const nint PngFile = 4;

    // Objective-C calls static functions, so the receiver is found by its delegate object.
    private static readonly ConcurrentDictionary<nint, MacWebView> Owners = new();
    private static readonly nint DelegateClass = CreateDelegateClass();
    private static readonly nint BaseViewClass = ObjectiveC.Class("WKWebView");
    private static readonly nint ViewClass = CreateViewClass();

    private readonly IReadOnlyDictionary<string, byte[]> _files;
    private readonly int _maximumMessageLength;
    private readonly nint _delegate;
    private readonly nint _contentController;
    private bool _disposed;

    /// <param name="files">File name to content. Names contain no directory.</param>
    /// <param name="startScript">Runs before any script of the page.</param>
    /// <param name="maximumMessageLength">Longer page messages are dropped.</param>
    public MacWebView(IReadOnlyDictionary<string, byte[]> files, string startScript, int maximumMessageLength)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(startScript);
        _files = files;
        _maximumMessageLength = maximumMessageLength;
        _delegate = ObjectiveC.Call(ObjectiveC.Call(DelegateClass, "alloc"), "init");
        Owners[_delegate] = this;

        var configuration = ObjectiveC.New("WKWebViewConfiguration");
        ObjectiveC.Call(configuration, "setWebsiteDataStore:",
            ObjectiveC.Call(ObjectiveC.Class("WKWebsiteDataStore"), "nonPersistentDataStore"));
        ObjectiveC.Call(configuration, "setURLSchemeHandler:forURLScheme:", _delegate, ObjectiveC.Text(Scheme));

        _contentController = ObjectiveC.Call(configuration, "userContentController");
        ObjectiveC.Call(_contentController, "retain");
        ObjectiveC.Call(_contentController, "addScriptMessageHandler:name:", _delegate, ObjectiveC.Text(HandlerName));
        var script = ObjectiveC.Call(ObjectiveC.Call(ObjectiveC.Class("WKUserScript"), "alloc"),
            "initWithSource:injectionTime:forMainFrameOnly:",
            ObjectiveC.Text(startScript), UserScriptAtDocumentStart, 1);
        ObjectiveC.Call(_contentController, "addUserScript:", script);
        ObjectiveC.Release(script);

        Handle = ObjectiveC.Call(ObjectiveC.Call(ViewClass, "alloc"),
            "initWithFrame:configuration:", new ObjectiveC.Rectangle(0, 0, 800, 600), configuration);
        ObjectiveC.Release(configuration);
        ObjectiveC.Call(Handle, "setNavigationDelegate:", _delegate);
        ObjectiveC.Call(Handle, "setUIDelegate:", _delegate);
        SetVisible(false);
    }

    /// <summary>The NSView to place in a window.</summary>
    public nint Handle { get; }

    public event Action<string>? MessageReceived;
    public event Action<string>? Failed;

    public void Load(string fileName)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var address = ObjectiveC.Call(ObjectiveC.Class("NSURL"), "URLWithString:", ObjectiveC.Text(Origin + fileName));
        ObjectiveC.Call(Handle, "loadRequest:",
            ObjectiveC.Call(ObjectiveC.Class("NSURLRequest"), "requestWithURL:", address));
    }

    /// <summary>A web view paints white until its page is styled. Transparent, it still runs.</summary>
    public void SetVisible(bool visible)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ObjectiveC.Call(Handle, "setAlphaValue:", visible ? 1.0 : 0.0);
    }

    public void Execute(string script)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ObjectiveC.Call(Handle, "evaluateJavaScript:completionHandler:", ObjectiveC.Text(script), 0);
    }

    /// <summary>Evaluate an expression whose value is a string. Any other value gives null.</summary>
    public Task<string?> EvaluateTextAsync(string script)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var completion = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        CompletionBlock.Pass((result, error) =>
        {
            if (error != 0)
                completion.TrySetException(new InvalidOperationException(Describe(error)));
            else
                completion.TrySetResult(ObjectiveC.ReadText(result, int.MaxValue));
        }, block => ObjectiveC.Call(Handle, "evaluateJavaScript:completionHandler:", ObjectiveC.Text(script), block));
        return completion.Task;
    }

    /// <summary>The page as it is painted now. No other window or desktop content is included.</summary>
    public Task<byte[]> CapturePngAsync()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var completion = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        CompletionBlock.Pass((image, error) =>
        {
            if (error != 0 || image == 0)
            {
                completion.TrySetException(new InvalidOperationException(Describe(error)));
                return;
            }
            var bitmap = ObjectiveC.Call(ObjectiveC.Class("NSBitmapImageRep"), "imageRepWithData:",
                ObjectiveC.Call(image, "TIFFRepresentation"));
            var png = ObjectiveC.Call(bitmap, "representationUsingType:properties:", PngFile,
                ObjectiveC.Call(ObjectiveC.Class("NSDictionary"), "dictionary"));
            completion.TrySetResult(ObjectiveC.ReadData(png));
        }, block => ObjectiveC.Call(Handle, "takeSnapshotWithConfiguration:completionHandler:", 0, block));
        return completion.Task;
    }

    /// <summary>Give the page the keyboard. False while the view is not in a window.</summary>
    public bool Focus()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var window = ObjectiveC.Call(Handle, "window");
        return window != 0 && ObjectiveC.IsTrue(ObjectiveC.Call(window, "makeFirstResponder:", Handle));
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        MessageReceived = null;
        Failed = null;
        ObjectiveC.Call(Handle, "stopLoading");
        ObjectiveC.Call(Handle, "setNavigationDelegate:", 0);
        ObjectiveC.Call(Handle, "setUIDelegate:", 0);
        // The controller retains its handler, which would keep both alive.
        ObjectiveC.Call(_contentController, "removeScriptMessageHandlerForName:", ObjectiveC.Text(HandlerName));
        ObjectiveC.Call(_contentController, "removeAllUserScripts");
        ObjectiveC.Release(_contentController);
        ObjectiveC.Call(Handle, "removeFromSuperview");
        Owners.TryRemove(_delegate, out _);
        ObjectiveC.Release(Handle);
        ObjectiveC.Release(_delegate);
    }

    private static string Describe(nint error) => error == 0
        ? "WebKit returned no result."
        : ObjectiveC.ReadText(ObjectiveC.Call(error, "localizedDescription"), 2048) ?? "WebKit reported an error.";

    /// <summary>The packaged file a URL names, or null for anything else.</summary>
    internal static string? FileNameFor(string? address)
    {
        if (address is null || !address.StartsWith(Origin, StringComparison.Ordinal))
            return null;
        var name = address[Origin.Length..];
        return name.Length > 0 && name.All(value => char.IsAsciiLetterOrDigit(value) || value is '.' or '-') ? name : null;
    }

    private static string ContentTypeFor(string name) => Path.GetExtension(name) switch
    {
        ".html" => "text/html",
        ".js" => "text/javascript",
        ".css" => "text/css",
        _ => "text/plain",
    };

    // WKWebView takes Command keys for its page before the menu bar is asked. On macOS 15 Copy
    // and Paste then never reached the menu. This view offers the keys to the menu first.
    private static nint CreateViewClass()
    {
        var type = ObjectiveC.objc_allocateClassPair(BaseViewClass, "SuttyWebView", 0);
        if (type == 0)
            throw new InvalidOperationException("The web view class could not be created.");
        ObjectiveC.AddMethod(type, "performKeyEquivalent:",
            (delegate* unmanaged<nint, nint, nint, byte>)&OnKeyEquivalent, "B@:@");
        ObjectiveC.objc_registerClassPair(type);
        return type;
    }

    [UnmanagedCallersOnly]
    private static byte OnKeyEquivalent(nint self, nint selector, nint key)
    {
        try
        {
            var menu = ObjectiveC.Call(ObjectiveC.Call(ObjectiveC.Class("NSApplication"), "sharedApplication"), "mainMenu");
            if (ObjectiveC.IsTrue(ObjectiveC.Call(menu, "performKeyEquivalent:", key)))
                return 1;
        }
        catch (Exception) { }
        return ObjectiveC.IsTrue(ObjectiveC.CallSuper(self, BaseViewClass, selector, key)) ? (byte)1 : (byte)0;
    }

    private static nint CreateDelegateClass()
    {
        var type = ObjectiveC.objc_allocateClassPair(ObjectiveC.Class("NSObject"), "SuttyWebViewDelegate", 0);
        if (type == 0)
            throw new InvalidOperationException("The web view delegate class could not be created.");
        ObjectiveC.AddProtocol(type, "WKScriptMessageHandler");
        ObjectiveC.AddProtocol(type, "WKNavigationDelegate");
        ObjectiveC.AddProtocol(type, "WKUIDelegate");
        ObjectiveC.AddProtocol(type, "WKURLSchemeHandler");
        ObjectiveC.AddMethod(type, "userContentController:didReceiveScriptMessage:",
            (delegate* unmanaged<nint, nint, nint, nint, void>)&OnMessage, "v@:@@");
        ObjectiveC.AddMethod(type, "webView:decidePolicyForNavigationAction:decisionHandler:",
            (delegate* unmanaged<nint, nint, nint, nint, nint, void>)&OnNavigation, "v@:@@@?");
        ObjectiveC.AddMethod(type, "webView:didFailProvisionalNavigation:withError:",
            (delegate* unmanaged<nint, nint, nint, nint, nint, void>)&OnLoadFailed, "v@:@@@");
        ObjectiveC.AddMethod(type, "webViewWebContentProcessDidTerminate:",
            (delegate* unmanaged<nint, nint, nint, void>)&OnProcessTerminated, "v@:@");
        ObjectiveC.AddMethod(type, "webView:createWebViewWithConfiguration:forNavigationAction:windowFeatures:",
            (delegate* unmanaged<nint, nint, nint, nint, nint, nint, nint>)&OnNewWindow, "@@:@@@@");
        ObjectiveC.AddMethod(type, "webView:startURLSchemeTask:",
            (delegate* unmanaged<nint, nint, nint, nint, void>)&OnStartTask, "v@:@@");
        ObjectiveC.AddMethod(type, "webView:stopURLSchemeTask:",
            (delegate* unmanaged<nint, nint, nint, nint, void>)&OnStopTask, "v@:@@");
        ObjectiveC.objc_registerClassPair(type);
        return type;
    }

    private static string? AddressOf(nint request) =>
        ObjectiveC.ReadText(ObjectiveC.Call(ObjectiveC.Call(request, "URL"), "absoluteString"), 2048);

    // No exception may unwind through WebKit, so every callback ends with a catch.

    [UnmanagedCallersOnly]
    private static void OnMessage(nint self, nint selector, nint controller, nint message)
    {
        try
        {
            if (Owners.TryGetValue(self, out var owner) &&
                ObjectiveC.ReadText(ObjectiveC.Call(message, "body"), owner._maximumMessageLength) is { Length: > 0 } text)
                owner.MessageReceived?.Invoke(text);
        }
        catch (Exception) { }
    }

    [UnmanagedCallersOnly]
    private static void OnNavigation(nint self, nint selector, nint view, nint action, nint decide)
    {
        var policy = NavigationCancel;
        try
        {
            if (Owners.TryGetValue(self, out var owner) &&
                FileNameFor(AddressOf(ObjectiveC.Call(action, "request"))) is { } name && owner._files.ContainsKey(name))
                policy = NavigationAllow;
        }
        catch (Exception) { }
        CompletionBlock.Call(decide, policy);
    }

    [UnmanagedCallersOnly]
    private static void OnLoadFailed(nint self, nint selector, nint view, nint navigation, nint error)
    {
        try
        {
            if (Owners.TryGetValue(self, out var owner))
                owner.Failed?.Invoke(Describe(error));
        }
        catch (Exception) { }
    }

    [UnmanagedCallersOnly]
    private static void OnProcessTerminated(nint self, nint selector, nint view)
    {
        try
        {
            if (Owners.TryGetValue(self, out var owner))
                owner.Failed?.Invoke("The WebKit content process ended.");
        }
        catch (Exception) { }
    }

    [UnmanagedCallersOnly]
    private static nint OnNewWindow(nint self, nint selector, nint view, nint configuration, nint action, nint features) => 0;

    [UnmanagedCallersOnly]
    private static void OnStartTask(nint self, nint selector, nint view, nint task)
    {
        try
        {
            if (Owners.TryGetValue(self, out var owner) &&
                FileNameFor(AddressOf(ObjectiveC.Call(task, "request"))) is { } name &&
                owner._files.TryGetValue(name, out var content))
            {
                var response = ObjectiveC.Call(ObjectiveC.Call(ObjectiveC.Class("NSURLResponse"), "alloc"),
                    "initWithURL:MIMEType:expectedContentLength:textEncodingName:",
                    ObjectiveC.Call(ObjectiveC.Call(task, "request"), "URL"),
                    ObjectiveC.Text(ContentTypeFor(name)), content.Length, ObjectiveC.Text("utf-8"));
                ObjectiveC.Call(task, "didReceiveResponse:", response);
                ObjectiveC.Release(response);
                ObjectiveC.Call(task, "didReceiveData:", ObjectiveC.Data(content));
                ObjectiveC.Call(task, "didFinish");
                return;
            }

            // NSURLErrorFileDoesNotExist
            ObjectiveC.Call(task, "didFailWithError:", ObjectiveC.Call(ObjectiveC.Class("NSError"),
                "errorWithDomain:code:userInfo:", ObjectiveC.Text("NSURLErrorDomain"), -1100, 0));
        }
        catch (Exception) { }
    }

    // Every task is finished before OnStartTask returns, so there is nothing to stop.
    [UnmanagedCallersOnly]
    private static void OnStopTask(nint self, nint selector, nint view, nint task) { }
}
