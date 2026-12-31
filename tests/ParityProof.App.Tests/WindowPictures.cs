using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace ParityProof.App.Tests;

/// <summary>
/// Saves a picture of every state of the main window at every size, and a page that shows them side by side.
/// </summary>
/// <param name="folder">Where the pictures are saved.</param>
/// <param name="userFolder">No picture may show a path in this folder.</param>
internal sealed class WindowPictures(string folder, string userFolder)
{
    public const string FOLDER_VARIABLE = "PARITYPROOF_SCREENSHOTS";

    /// <summary>
    /// Null unless the environment names a folder for the pictures.
    /// </summary>
    public static WindowPictures? FromEnvironment() =>
        Environment.GetEnvironmentVariable(FOLDER_VARIABLE) is { Length: > 0 } folder
            ? new WindowPictures(Path.GetFullPath(folder), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))
            : null;

    /// <summary>
    /// A short folder for the card and the backups, because its path is in the pictures. Null if it is in use.
    /// </summary>
    public static string? FindFolderForSampleFiles()
    {
        string media = Path.Combine(Path.GetTempPath(), "media");
        return Directory.Exists(media) ? null : media;
    }

    public void Save(MainWindowHarness app, WindowScene scene, WindowView view)
    {
        RefusePersonalPaths(app);
        app.SaveScreenshot(Path.Combine(folder, GetFileName(scene, view)));
        File.WriteAllText(Path.Combine(folder, "index.html"), CreatePage());
    }

    // A temporary folder can be inside the folder of the user, for example on Windows.
    private void RefusePersonalPaths(MainWindowHarness app)
    {
        string? personal = FindTexts(app)
            .FirstOrDefault(text => userFolder.Length > 1 && text.Contains(userFolder, StringComparison.OrdinalIgnoreCase));
        if (personal is not null)
        {
            throw new InvalidOperationException(
                $"The picture would show \"{personal}\". Set the folder for temporary files (TMPDIR, or TEMP and TMP on " +
                "Windows) to one outside your user folder.");
        }
    }

    /// <summary>
    /// Every text that a picture of the window shows.
    /// </summary>
    public static IEnumerable<string> FindTexts(MainWindowHarness app) => app.Window.GetVisualDescendants().OfType<Control>()
        .Where(control => control.IsEffectivelyVisible)
        .Select(control => (control as TextBlock)?.Text ?? (control as TextBox)?.Text)
        .OfType<string>();

    private static string GetFileName(WindowScene scene, WindowView view) => $"{scene.Name}-{view}.png";

    private static string CreatePage()
    {
        StringBuilder page = new();
        page.Append(
            """
            <!DOCTYPE html>
            <html lang="en">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>ParityProof: every window state</title>
            <style>
            body { margin: 24px; font: 16px/1.5 system-ui, sans-serif; color: #1c1c1a; background: #f4f4f1; }
            nav { columns: 18em; }
            section > div { display: flex; gap: 16px; align-items: flex-start; overflow-x: auto; padding-bottom: 12px; }
            figure { flex: none; width: 560px; margin: 0; }
            img { display: block; width: 100%; min-height: 40px; border: 1px solid #aaaaa5; }
            </style>
            </head>
            <body>
            <h1>ParityProof: every window state</h1>
            <p>Select a picture to see it at full size. A picture is missing when the test of its state stopped before it.</p>
            <nav>

            """);
        foreach (WindowScene scene in WindowScenes.All)
        {
            page.Append($"<a href=\"#{scene.Name}\">{WebUtility.HtmlEncode(scene.Description)}</a><br>\n");
        }

        page.Append("</nav>\n");
        foreach (WindowScene scene in WindowScenes.All)
        {
            string description = WebUtility.HtmlEncode(scene.Description);
            page.Append($"<section id=\"{scene.Name}\">\n<h2>{description}</h2>\n<div>\n");
            foreach (WindowView view in WindowView.All)
            {
                string file = GetFileName(scene, view);
                page.Append(
                    $"<figure><a href=\"{file}\"><img src=\"{file}\" alt=\"{description}, {view.Description}\" loading=\"lazy\"></a>" +
                    $"<figcaption>{view.Description}</figcaption></figure>\n");
            }

            page.Append("</div>\n</section>\n");
        }

        return page.Append("</body>\n</html>\n").ToString();
    }
}
