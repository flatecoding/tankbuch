using Google.Android.Material.AppBar;
using Microsoft.Maui.Controls.Handlers.Compatibility;
using Toolbar = AndroidX.AppCompat.Widget.Toolbar;
using Microsoft.Maui.Controls.Platform.Compatibility;
using Microsoft.Maui.Platform;

namespace Tankbuch.App.Droid;

/// <summary>
/// Ab Android 15 zeichnet die App hinter der Statusleiste. Dort liegt die AppBarLayout-Leiste der Shell,
/// die MAUI nicht mitfärbt – sie behält das Blau aus dem Android-Theme. Dieser Renderer gibt ihr dieselbe
/// Farbe wie der Titelleiste, damit die Statusleiste im dunklen Design nicht blau bleibt.
/// </summary>
public sealed class TankbuchShellRenderer : ShellRenderer
{
    protected override IShellToolbarAppearanceTracker CreateToolbarAppearanceTracker() =>
        new AppBarAppearanceTracker(this, base.CreateToolbarAppearanceTracker());

    private sealed class AppBarAppearanceTracker(IShellContext context, IShellToolbarAppearanceTracker inner) : IShellToolbarAppearanceTracker
    {
        public void SetAppearance(Toolbar toolbar, IShellToolbarTracker toolbarTracker, ShellAppearance appearance)
        {
            inner.SetAppearance(toolbar, toolbarTracker, appearance);
            if (toolbar.Parent is AppBarLayout appBar && appearance.BackgroundColor is { } color)
            {
                appBar.SetBackgroundColor(color.ToPlatform());
            }
        }

        public void ResetAppearance(Toolbar toolbar, IShellToolbarTracker toolbarTracker)
        {
            inner.ResetAppearance(toolbar, toolbarTracker);
            if (toolbar.Parent is AppBarLayout appBar && context.Shell is { } shell)
            {
                appBar.SetBackgroundColor(Shell.GetBackgroundColor(shell)?.ToPlatform() ?? Android.Graphics.Color.Transparent);
            }
        }

        public void Dispose() => inner.Dispose();
    }
}
