using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace DeskControl.UI;

internal partial class SpaceOverlayWindow : Window
{
    private readonly DispatcherTimer _hideTimer;
    private int _noticeGeneration;

    public SpaceNotice? LastNotice { get; private set; }
    public bool IsShowingOverlay => IsVisible && RootCard.Opacity > 0.01;

    public SpaceOverlayWindow(bool isDark)
    {
        ThemeManager.EnsureStylesLoaded(Resources);
        InitializeComponent();

        _hideTimer = new DispatcherTimer(DispatcherPriority.Normal);
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            BeginFadeOut(_noticeGeneration);
        };

        SourceInitialized += (_, _) =>
        {
            NativeMethods.MakeNonActivatingOverlay(this);
        };

        ApplyTheme(isDark);
    }

    public void ApplyTheme(bool isDark)
    {
        ThemeManager.ApplyPalette(Resources, isDark);
    }

    public void ShowNotice(SpaceNotice notice, bool isDark)
    {
        ArgumentNullException.ThrowIfNull(notice);

        LastNotice = notice;
        int gen = unchecked(++_noticeGeneration);
        _hideTimer.Stop();

        ApplyTheme(isDark);

        string name = string.IsNullOrWhiteSpace(notice.Name) ? $"Space {Math.Max(1, notice.Position)}" : notice.Name;
        int total = Math.Max(1, notice.Total);
        int pos = Math.Clamp(notice.Position, 1, total);

        NoticeNameText.Text = name;
        PositionText.Text = $"{pos} / {total}";
        DisplayNameText.Text = string.IsNullOrWhiteSpace(notice.Display.Name) ? notice.Display.Id : notice.Display.Name;
        BuildDots(pos, total);

        // Pre-place near target monitor DIP coordinates before showing to minimize cross-DPI jump.
        var preDip = NativeMethods.PhysicalRectToDip(notice.Display.WorkArea);
        if (preDip.Width > 0 && preDip.Height > 0)
        {
            Left = preDip.Left + Math.Max(0, (preDip.Width - 220) / 2.0);
            Top = Math.Max(preDip.Top + 12, preDip.Bottom - 84);
        }

        if (!IsVisible)
            Show();

        UpdateLayout();
        NativeMethods.PositionOverlayInWorkArea(this, notice.Display.WorkArea);

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (gen != _noticeGeneration || !IsVisible) return;
            NativeMethods.PositionOverlayInWorkArea(this, notice.Display.WorkArea);
        });

        AnimateIn();

        int durationMs = notice.Milliseconds > 0 ? Math.Clamp(notice.Milliseconds, 200, 10000) : 1050;
        _hideTimer.Interval = TimeSpan.FromMilliseconds(durationMs);
        _hideTimer.Start();
    }

    private void BuildDots(int position, int total)
    {
        DotsPanel.Children.Clear();
        int count = Math.Min(total, 10);
        int activeIdx = total <= 10
            ? position - 1
            : (int)Math.Round((position - 1) * (count - 1) / (double)(total - 1));

        for (int i = 0; i < count; i++)
        {
            bool active = i == activeIdx;
            var dot = new System.Windows.Controls.Border
            {
                Width = active ? 14 : 5,
                Height = 5,
                CornerRadius = new CornerRadius(2.5),
                Margin = new Thickness(i == 0 ? 0 : 3, 0, 0, 0)
            };
            dot.SetResourceReference(
                System.Windows.Controls.Border.BackgroundProperty,
                active ? "AccentBrush" : "ControlBorderBrush");
            DotsPanel.Children.Add(dot);
        }
    }

    private void AnimateIn()
    {
        RootCard.BeginAnimation(OpacityProperty, null);
        CardSlideTransform.BeginAnimation(TranslateTransform.YProperty, null);

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var fadeIn = new DoubleAnimation(Math.Max(0.2, RootCard.Opacity), 1.0, TimeSpan.FromMilliseconds(130))
        {
            EasingFunction = ease
        };
        var slideIn = new DoubleAnimation(6.0, 0.0, TimeSpan.FromMilliseconds(150))
        {
            EasingFunction = ease
        };

        RootCard.BeginAnimation(OpacityProperty, fadeIn);
        CardSlideTransform.BeginAnimation(TranslateTransform.YProperty, slideIn);
    }

    private void BeginFadeOut(int expectedGeneration)
    {
        if (expectedGeneration != _noticeGeneration || !IsVisible)
            return;

        var fadeOut = new DoubleAnimation(RootCard.Opacity, 0.0, TimeSpan.FromMilliseconds(150))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        fadeOut.Completed += (_, _) =>
        {
            if (expectedGeneration != _noticeGeneration)
                return;
            if (IsVisible)
                Hide();
        };
        RootCard.BeginAnimation(OpacityProperty, fadeOut);
    }

    public void CloseImmediate()
    {
        unchecked { _noticeGeneration++; }
        _hideTimer.Stop();
        Close();
    }
}
