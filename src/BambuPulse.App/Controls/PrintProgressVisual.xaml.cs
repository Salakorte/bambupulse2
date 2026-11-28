using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace BambuPulse.App.Controls;

public partial class PrintProgressVisual : UserControl
{
    public static readonly DependencyProperty AnimatePrintProperty = DependencyProperty.Register(
        nameof(AnimatePrint), typeof(bool), typeof(PrintProgressVisual),
        new PropertyMetadata(false, (owner, _) => ((PrintProgressVisual)owner).RefreshCycle()));

    public static readonly DependencyProperty BuildFractionProperty = DependencyProperty.Register(
        nameof(BuildFraction), typeof(double), typeof(PrintProgressVisual),
        new PropertyMetadata(0d));

    public static readonly DependencyProperty ForceMotionProperty = DependencyProperty.Register(
        nameof(ForceMotion), typeof(bool), typeof(PrintProgressVisual),
        new PropertyMetadata(false, (owner, _) => ((PrintProgressVisual)owner).UpdateCarriageMotion()));

    private static readonly TimeSpan GaugeTime = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan SceneTime = TimeSpan.FromSeconds(5);
    private readonly DispatcherTimer cycle = new(DispatcherPriority.Background);
    private bool showingScene;
    internal Func<bool> MotionAllowed { get; set; } = () => SystemParameters.ClientAreaAnimation;

    public PrintProgressVisual()
    {
        InitializeComponent();
        cycle.Tick += (_, _) => SwitchStage();
    }

    public bool AnimatePrint { get => (bool)GetValue(AnimatePrintProperty); set => SetValue(AnimatePrintProperty, value); }
    public double BuildFraction { get => (double)GetValue(BuildFractionProperty); set => SetValue(BuildFractionProperty, value); }

    public bool ForceMotion { get => (bool)GetValue(ForceMotionProperty); set => SetValue(ForceMotionProperty, value); }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        SystemParameters.StaticPropertyChanged += OnSystemSettings;
        RefreshCycle();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        SystemParameters.StaticPropertyChanged -= OnSystemSettings;
        StopCycle();
    }

    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) => RefreshCycle();
    private void OnSystemSettings(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.ClientAreaAnimation))
            Dispatcher.InvokeAsync(UpdateCarriageMotion, DispatcherPriority.Normal);
    }

    private bool CanAlternate => IsLoaded && IsVisible && AnimatePrint;
    private bool AnimateMotion => ForceMotion || MotionAllowed();

    private void RefreshCycle()
    {
        if (!CanAlternate) { StopCycle(); return; }
        if (cycle.IsEnabled) return;
        cycle.Interval = GaugeTime;
        cycle.Start();
    }

    private void StopCycle()
    {
        cycle.Stop();
        if (showingScene) SetStage(false, false);
    }

    private void SwitchStage()
    {
        if (!CanAlternate) { StopCycle(); return; }
        SetStage(!showingScene, true);
        cycle.Interval = showingScene ? SceneTime : GaugeTime;
    }

    private void SetStage(bool scene, bool fade)
    {
        showingScene = scene;
        var incoming = scene ? PrinterStage : GaugeStage;
        var outgoing = scene ? GaugeStage : PrinterStage;
        outgoing.BeginAnimation(OpacityProperty, null);
        outgoing.Visibility = Visibility.Collapsed;
        incoming.Visibility = Visibility.Visible;
        if (fade && AnimateMotion)
        {
            incoming.BeginAnimation(OpacityProperty, new DoubleAnimation(0.4, 1, TimeSpan.FromMilliseconds(220))
            {
                FillBehavior = FillBehavior.Stop
            });
        }

        UpdateCarriageMotion();
    }

    private void UpdateCarriageMotion()
    {
        Illustration?.BeginAnimation(PrinterIllustration.ToolPositionProperty, showingScene && AnimateMotion && CanAlternate ? new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(730))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        } : null);
    }

}
