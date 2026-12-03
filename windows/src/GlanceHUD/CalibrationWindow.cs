using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using GlanceCore;

namespace GlanceHUD;

/// <summary>
/// One-time calibration: a full-screen dimmed overlay on the primary monitor where the user drags a rectangle to
/// pick the capture region. Releasing the mouse confirms; Esc (or a right click) cancels. The result is a
/// <see cref="CaptureRect"/> in physical pixels of the primary monitor, top-left origin, or null when cancelled.
/// </summary>
internal sealed class CalibrationWindow : Window
{
    private readonly Canvas _canvas = new()
    {
        // Alpha 1/255 everywhere: invisible on top of the dimming, but it keeps the clear "hole" over the
        // selection hit-testable (a layered window passes clicks through fully transparent pixels).
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
    };

    private readonly Path _dim = new() { Fill = new SolidColorBrush(Color.FromArgb(102, 0, 0, 0)) }; // 0.4
    private readonly Rectangle _border = new() { Stroke = Brushes.White, StrokeThickness = 1.5, Visibility = Visibility.Collapsed };
    private readonly TextBlock _sizeLabel = Label();
    private readonly TextBlock _hint = Label();
    private readonly PrimaryScreen _screen;
    private readonly Action<CaptureRect?> _onFinish;
    private Point? _start;
    private Rect _selection = Rect.Empty;
    private bool _finished;
    private bool _closed;

    public CalibrationWindow(Action<CaptureRect?> onFinish)
    {
        _onFinish = onFinish;
        _screen = PrimaryScreen.Get();
        Title = "GlanceHUD";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Cursor = Cursors.Cross;
        // The whole primary monitor (taskbar included), in DIPs; its origin is (0, 0).
        Left = 0;
        Top = 0;
        Width = _screen.Bounds.Width / _screen.Scale;
        Height = _screen.Bounds.Height / _screen.Scale;

        _hint.Text = UIText.CalibrationHint;
        _sizeLabel.Visibility = Visibility.Collapsed;
        _canvas.Children.Add(_dim);
        _canvas.Children.Add(_border);
        _canvas.Children.Add(_sizeLabel);
        _canvas.Children.Add(_hint);
        Content = _canvas;

        Loaded += (_, _) => Redraw();
        SizeChanged += (_, _) => Redraw();
        MouseLeftButtonDown += OnMouseDown;
        MouseMove += OnMouseMove;
        MouseLeftButtonUp += OnMouseUp;
        MouseRightButtonUp += (_, _) => Complete(null);
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Complete(null);
        };
        // Closed some other way (Alt+F4): same as cancelling.
        Closed += (_, _) =>
        {
            _closed = true;
            Complete(null);
        };
    }

    /// <summary>Shows the overlay and takes keyboard focus, so Esc reaches it.</summary>
    public void Begin()
    {
        Show();
        Activate();
        Keyboard.Focus(this);
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        var point = e.GetPosition(_canvas);
        _start = point;
        _selection = new Rect(point, point);
        CaptureMouse();
        Redraw();
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (_start is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
        _selection = new Rect(start, e.GetPosition(_canvas)); // Rect(Point, Point) normalises the drag direction
        Redraw();
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        ReleaseMouseCapture();
        if (_start is null) return;
        var rect = ToCaptureRect(_selection);
        if (rect is not null)
        {
            Complete(rect);
        }
        else
        {
            // Too small to be a real selection; let the user try again.
            _start = null;
            _selection = Rect.Empty;
            Redraw();
        }
    }

    /// <summary>DIP selection → physical pixels of the primary monitor, through WPF's own DIP-to-screen mapping.</summary>
    private CaptureRect? ToCaptureRect(Rect selection)
    {
        if (selection.IsEmpty) return null;
        var topLeft = _canvas.PointToScreen(selection.TopLeft);
        var bottomRight = _canvas.PointToScreen(selection.BottomRight);
        var pixels = new RectD(topLeft.X - _screen.Bounds.Left, topLeft.Y - _screen.Bounds.Top,
            bottomRight.X - topLeft.X, bottomRight.Y - topLeft.Y);
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        return CaptureRect.FromSelection(pixels, new SizeD(_screen.Bounds.Width, _screen.Bounds.Height),
            minSize: 20 * scale);
    }

    private void Complete(CaptureRect? rect)
    {
        if (_finished) return;
        _finished = true;
        if (!_closed) Close();
        _onFinish(rect);
    }

    private void Redraw()
    {
        var bounds = new Rect(0, 0, Math.Max(_canvas.ActualWidth, Width), Math.Max(_canvas.ActualHeight, Height));
        var hasSelection = !_selection.IsEmpty && _selection.Width > 0 && _selection.Height > 0;
        // Dim everything except the selection, which shows through unchanged.
        _dim.Data = hasSelection
            ? new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(bounds), new RectangleGeometry(_selection))
            : new RectangleGeometry(bounds);

        if (hasSelection)
        {
            _border.Visibility = Visibility.Visible;
            _border.Width = _selection.Width;
            _border.Height = _selection.Height;
            Canvas.SetLeft(_border, _selection.X);
            Canvas.SetTop(_border, _selection.Y);

            // The size that will actually be captured, in pixels.
            var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            _sizeLabel.Text = string.Create(CultureInfo.InvariantCulture,
                $"{(int)(_selection.Width * scale)} × {(int)(_selection.Height * scale)}");
            _sizeLabel.Visibility = Visibility.Visible;
            Place(_sizeLabel, _selection.X + _selection.Width / 2, _selection.Y - 14);
        }
        else
        {
            _border.Visibility = Visibility.Collapsed;
            _sizeLabel.Visibility = Visibility.Collapsed;
        }
        Place(_hint, bounds.Width / 2, 60);
    }

    /// <summary>Centres <paramref name="label"/> horizontally on <paramref name="centerX"/> with its bottom at <paramref name="bottom"/>.</summary>
    private static void Place(TextBlock label, double centerX, double bottom)
    {
        label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(label, centerX - label.DesiredSize.Width / 2);
        Canvas.SetTop(label, bottom - label.DesiredSize.Height);
    }

    private static TextBlock Label() => new()
    {
        FontFamily = HudView.Monospace,
        FontSize = 13,
        FontWeight = FontWeights.Medium,
        Foreground = Brushes.White,
        IsHitTestVisible = false,
        Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 3, ShadowDepth = 0, Opacity = 1 },
    };
}
