using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace KeyboardStudio.Controls;

/// <summary>
/// A Fluent UI System icon (20 × 20 units, see Themes/Icons.xaml) in the inherited text color, drawn outlined or, when
/// <see cref="IsFilled"/> is set (a selected menu item), filled.
/// </summary>
public sealed class FluentIcon : FrameworkElement
{
    public static readonly DependencyProperty RegularProperty = DependencyProperty.Register(nameof(Regular), typeof(Geometry), typeof(FluentIcon),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FilledProperty = DependencyProperty.Register(nameof(Filled), typeof(Geometry), typeof(FluentIcon),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty IsFilledProperty = DependencyProperty.Register(nameof(IsFilled), typeof(bool), typeof(FluentIcon),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(FluentIcon),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    public Geometry? Regular { get => (Geometry?)GetValue(RegularProperty); set => SetValue(RegularProperty, value); }
    public Geometry? Filled { get => (Geometry?)GetValue(FilledProperty); set => SetValue(FilledProperty, value); }
    public bool IsFilled { get => (bool)GetValue(IsFilledProperty); set => SetValue(IsFilledProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    public FluentIcon()
    {
        Width = 20;
        Height = 20;
        SnapsToDevicePixels = true;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var g = IsFilled && Filled is not null ? Filled : Regular;
        if (g is null) return;
        double scale = Math.Min(ActualWidth, ActualHeight) / 20;
        dc.PushTransform(new ScaleTransform(scale, scale));
        dc.DrawGeometry(Foreground, null, g);
        dc.Pop();
    }
}
