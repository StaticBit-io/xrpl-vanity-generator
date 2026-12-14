using Foundation;
using UIKit;
using UniformTypeIdentifiers;
using XrplVanity.App.Core.Services;

namespace XrplVanity.App.Services;

/// <summary>
/// The Mac clipboard. A seed is put on the general pasteboard as local-only (never synced to other
/// devices through Universal Clipboard) with an expiry, and is also cleared by a timer and on exit
/// when the pasteboard still holds it.
/// </summary>
public sealed class MacClipboardService : IClipboardService
{
    private readonly object _gate = new();
    private CancellationTokenSource? _pendingClear;
    private string? _pendingSecret;

    public Task CopyAsync(string text)
    {
        CancelPendingClear();
        return MainThread.InvokeOnMainThreadAsync(() => { UIPasteboard.General.String = text; });
    }

    public async Task CopySecretAsync(string text, TimeSpan clearAfter)
    {
        CancellationTokenSource cts = new();
        lock (_gate)
        {
            _pendingClear?.Cancel();
            _pendingClear?.Dispose();
            _pendingClear = cts;
            _pendingSecret = text;
        }

        try
        {
            await MainThread.InvokeOnMainThreadAsync(() => SetSecretText(text, clearAfter));
        }
        catch (Exception)
        {
            lock (_gate)
            {
                if (ReferenceEquals(_pendingClear, cts))
                {
                    _pendingClear = null;
                    _pendingSecret = null;
                }
            }

            cts.Cancel();
            cts.Dispose();
            throw;
        }

        _ = ClearLaterAsync(text, clearAfter, cts);
    }

    public async Task ClearPendingSecretAsync()
    {
        string? secret;
        lock (_gate)
        {
            secret = _pendingSecret;
            _pendingClear?.Cancel();
            _pendingClear?.Dispose();
            _pendingClear = null;
            _pendingSecret = null;
        }

        if (secret is not null)
        {
            await ClearIfStillHoldsAsync(secret);
        }
    }

    private static void SetSecretText(string text, TimeSpan clearAfter)
    {
        NSDictionary<NSString, NSObject> item = new(new NSString(UTTypes.Utf8PlainText.Identifier), new NSString(text));
        UIPasteboardOptions options = new()
        {
            LocalOnly = true,
            ExpirationDate = NSDate.FromTimeIntervalSinceNow(clearAfter.TotalSeconds),
        };
        UIPasteboard.General.SetItems(new[] { item }, options.Dictionary);
    }

    private static async Task ClearIfStillHoldsAsync(string secret)
    {
        try
        {
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                if (string.Equals(UIPasteboard.General.String, secret, StringComparison.Ordinal))
                {
                    UIPasteboard.General.Items = Array.Empty<NSDictionary>();
                }
            });
        }
        catch (Exception)
        {
            // Best effort; never hold up or fault the exit path.
        }
    }

    private void CancelPendingClear()
    {
        lock (_gate)
        {
            _pendingClear?.Cancel();
            _pendingClear?.Dispose();
            _pendingClear = null;
            _pendingSecret = null;
        }
    }

    private async Task ClearLaterAsync(string text, TimeSpan delay, CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(delay, cts.Token);
            await ClearIfStillHoldsAsync(text);
        }
        catch (OperationCanceledException)
        {
            // A newer copy superseded this one.
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_pendingClear, cts))
                {
                    _pendingClear = null;
                    _pendingSecret = null;
                }
            }

            cts.Dispose();
        }
    }
}
