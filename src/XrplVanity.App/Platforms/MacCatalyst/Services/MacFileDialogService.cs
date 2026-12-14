using Foundation;
using UIKit;
using UniformTypeIdentifiers;
using XrplVanity.App.Core.Services;

namespace XrplVanity.App.Services;

/// <summary>
/// Mac Catalyst has no save panel that hands back a path before the file exists, so the user picks
/// a folder and the file goes into it under the suggested name; an existing file is never
/// overwritten — a free name such as "xrpl-vanity (2).tsv" is used instead.
/// </summary>
public sealed class MacFileDialogService : IFileDialogService
{
    public Task<string?> PickSaveAsync(string suggestedName, string label, string extension)
    {
        TaskCompletionSource<string?> result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        MainThread.BeginInvokeOnMainThread(() =>
        {
            UIViewController? owner = Platform.GetCurrentUIViewController();
            if (owner is null)
            {
                result.TrySetResult(null);
                return;
            }

            UIDocumentPickerViewController picker = new(new[] { UTTypes.Folder }, asCopy: false)
            {
                AllowsMultipleSelection = false,
                DirectoryUrl = NSUrl.FromFilename(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
            };
            picker.DidPickDocumentAtUrls += (_, e) =>
            {
                NSUrl? folder = e.Urls.FirstOrDefault();
                if (folder?.Path is not string path)
                {
                    result.TrySetResult(null);
                    return;
                }

                // Kept open for the process lifetime: the caller writes after this returns.
                folder.StartAccessingSecurityScopedResource();
                result.TrySetResult(FreePath(path, suggestedName, extension));
            };
            picker.WasCancelled += (_, _) => result.TrySetResult(null);
            owner.PresentViewController(picker, true, null);
        });

        return result.Task;
    }

    private static string FreePath(string folder, string suggestedName, string extension)
    {
        string stem = Path.GetFileNameWithoutExtension(suggestedName);
        string candidate = Path.Combine(folder, stem + extension);
        for (int n = 2; File.Exists(candidate); n++)
        {
            candidate = Path.Combine(folder, $"{stem} ({n}){extension}");
        }

        return candidate;
    }
}
