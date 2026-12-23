// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// One look for everything Windows would otherwise draw itself: right-click menus, drop-downs,
// tooltips and scroll bars. Before this they were plain white Windows controls on top of the app.
// Ui.Install(theme) puts these styles in the application's resources; every menu, ComboBox, ToolTip
// and ScrollBar then picks them up by itself.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Shutter.UI;

public static partial class Ui
{
    /// Room around a floating card for its shadow. Menus are shifted back by this much, so the card
    /// itself still opens at the pointer or lines up with its box.
    public const double Shadow = 14;

    static ResourceDictionary? installed;

    public static void Install(Theme t)
    {
        if (Application.Current is not { } app) return;
        string Hex(Color c, double a = 1) => $"#{(byte)Math.Round(a * 255):X2}{c.R:X2}{c.G:X2}{c.B:X2}";
        var xaml = Xaml.Replace("$menu", Hex(t.Menu)).Replace("$field", Hex(t.Field)).Replace("$line", Hex(t.Line))
            .Replace("$t1", Hex(t.T1)).Replace("$t2", Hex(t.T2)).Replace("$hover", Hex(t.T1, 0.10)).Replace("$thumb", Hex(t.T1, 0.22))
            .Replace("$focus", Hex(t.T1, 0.45)).Replace("$shade", t.Dark ? "0.55" : "0.22");
        var d = (ResourceDictionary)XamlReader.Parse(xaml);
        if (installed != null) app.Resources.MergedDictionaries.Remove(installed);
        app.Resources.MergedDictionaries.Add(d);
        installed = d;
    }

    /// A menu item. Null action: shown greyed out, to say why something can't be done.
    public static MenuItem Item(string label, Action? run, string key = "")
    {
        var i = new MenuItem { Header = label, InputGestureText = key, IsEnabled = run != null };
        if (run != null) i.Click += (_, _) => run();
        return i;
    }

    /// Right-click in a text box: the built-in menu can't be restyled, so this stands in for it.
    public static ContextMenu EditMenu(bool pasteOnly = false)
    {
        var m = new ContextMenu();
        void Add(string label, RoutedUICommand c, string key) => m.Items.Add(new MenuItem { Header = label, Command = c, InputGestureText = key });
        if (!pasteOnly) { Add("Cut", ApplicationCommands.Cut, "Ctrl+X"); Add("Copy", ApplicationCommands.Copy, "Ctrl+C"); }
        Add("Paste", ApplicationCommands.Paste, "Ctrl+V");
        if (!pasteOnly) { m.Items.Add(new Separator()); Add("Select all", ApplicationCommands.SelectAll, "Ctrl+A"); }
        m.Opened += (_, _) => { foreach (var i in m.Items.OfType<MenuItem>()) i.CommandTarget = m.PlacementTarget; };
        return m;
    }

    /// The outline a control gets when it's reached with the keyboard.
    public static Style Focus(Theme t, double radius)
    {
        var b = new FrameworkElementFactory(typeof(Border));
        b.SetValue(Border.BorderBrushProperty, t.Ink(0.6));
        b.SetValue(Border.BorderThicknessProperty, new Thickness(2));
        b.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
        b.SetValue(FrameworkElement.MarginProperty, new Thickness(-3));
        b.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
        var s = new Style(typeof(Control));
        s.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(Control)) { VisualTree = b }));
        return s;
    }

    /// The app's own icon, at its largest size.
    public static ImageSource? AppIcon()
    {
        try
        {
            var d = BitmapDecoder.Create(new Uri("pack://application:,,,/Shutter.UI;component/icon.ico"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            return d.Frames.OrderByDescending(f => f.PixelWidth).First();
        }
        catch (Exception e) when (e is System.IO.IOException or NotSupportedException or FormatException) { return null; }
    }

    // The shadow is on its own Border behind the card: an Effect on the card would blur its text.
    const string Xaml = """
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
  <Style x:Key="Shade" TargetType="Border">
    <Setter Property="Background" Value="$menu"/>
    <Setter Property="CornerRadius" Value="10"/>
    <Setter Property="Margin" Value="14"/>
    <Setter Property="Effect"><Setter.Value><DropShadowEffect BlurRadius="16" ShadowDepth="4" Direction="270" Opacity="$shade" Color="Black"/></Setter.Value></Setter>
  </Style>
  <Style x:Key="Card" TargetType="Border">
    <Setter Property="Background" Value="$menu"/>
    <Setter Property="BorderBrush" Value="$line"/>
    <Setter Property="BorderThickness" Value="1"/>
    <Setter Property="CornerRadius" Value="10"/>
    <Setter Property="Margin" Value="14"/>
    <Setter Property="SnapsToDevicePixels" Value="True"/>
  </Style>

  <Style x:Key="Invisible" TargetType="RepeatButton">
    <Setter Property="Focusable" Value="False"/>
    <Setter Property="IsTabStop" Value="False"/>
    <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="RepeatButton"><Border Background="Transparent"/></ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType="ScrollBar">
    <Setter Property="Background" Value="Transparent"/>
    <Style.Triggers>
      <Trigger Property="Orientation" Value="Vertical">
        <Setter Property="Width" Value="12"/>
        <Setter Property="MinWidth" Value="12"/>
        <Setter Property="Template"><Setter.Value>
          <ControlTemplate TargetType="ScrollBar">
            <Grid Background="Transparent">
              <Track x:Name="PART_Track" IsDirectionReversed="True">
                <Track.DecreaseRepeatButton><RepeatButton Command="ScrollBar.PageUpCommand" Style="{StaticResource Invisible}"/></Track.DecreaseRepeatButton>
                <Track.IncreaseRepeatButton><RepeatButton Command="ScrollBar.PageDownCommand" Style="{StaticResource Invisible}"/></Track.IncreaseRepeatButton>
                <Track.Thumb>
                  <Thumb MinHeight="28">
                    <Thumb.Template><ControlTemplate TargetType="Thumb"><Grid Background="Transparent"><Border x:Name="b" Background="$thumb" CornerRadius="3" Width="6"/></Grid>
                      <ControlTemplate.Triggers><Trigger Property="IsMouseOver" Value="True"><Setter TargetName="b" Property="Background" Value="$focus"/></Trigger></ControlTemplate.Triggers>
                    </ControlTemplate></Thumb.Template>
                  </Thumb>
                </Track.Thumb>
              </Track>
            </Grid>
          </ControlTemplate>
        </Setter.Value></Setter>
      </Trigger>
    </Style.Triggers>
  </Style>

  <Style TargetType="ToolTip">
    <Setter Property="OverridesDefaultStyle" Value="True"/>
    <Setter Property="HasDropShadow" Value="False"/>
    <Setter Property="Foreground" Value="$t1"/>
    <Setter Property="FontFamily" Value="Segoe UI Variable Text, Segoe UI"/>
    <Setter Property="FontSize" Value="12.5"/>
    <Setter Property="Template"><Setter.Value>
      <ControlTemplate TargetType="ToolTip">
        <Grid>
          <Border Style="{StaticResource Shade}"/>
          <Border Style="{StaticResource Card}" Padding="11,7,11,8">
            <TextBlock Text="{Binding Content, RelativeSource={RelativeSource TemplatedParent}}" Foreground="{TemplateBinding Foreground}" TextWrapping="Wrap" MaxWidth="280"/>
          </Border>
        </Grid>
      </ControlTemplate>
    </Setter.Value></Setter>
  </Style>

  <Style TargetType="ContextMenu">
    <Setter Property="OverridesDefaultStyle" Value="True"/>
    <Setter Property="HasDropShadow" Value="False"/>
    <Setter Property="SnapsToDevicePixels" Value="True"/>
    <Setter Property="HorizontalOffset" Value="-12"/>
    <Setter Property="VerticalOffset" Value="-12"/>
    <Setter Property="Foreground" Value="$t1"/>
    <Setter Property="FontFamily" Value="Segoe UI Variable Text, Segoe UI"/>
    <Setter Property="FontSize" Value="13"/>
    <Setter Property="Template"><Setter.Value>
      <ControlTemplate TargetType="ContextMenu">
        <Grid>
          <Border Style="{StaticResource Shade}"/>
          <Border Style="{StaticResource Card}" Padding="5" MinWidth="170" MaxWidth="420">
            <ScrollViewer VerticalScrollBarVisibility="Auto" Focusable="False">
              <ItemsPresenter KeyboardNavigation.DirectionalNavigation="Cycle"/>
            </ScrollViewer>
          </Border>
        </Grid>
      </ControlTemplate>
    </Setter.Value></Setter>
  </Style>
  <Style TargetType="MenuItem">
    <Setter Property="OverridesDefaultStyle" Value="True"/>
    <Setter Property="Foreground" Value="$t1"/>
    <Setter Property="Template"><Setter.Value>
      <ControlTemplate TargetType="MenuItem">
        <Border x:Name="b" Background="Transparent" CornerRadius="6" Padding="10,6,10,7">
          <DockPanel x:Name="c">
            <TextBlock x:Name="k" DockPanel.Dock="Right" Text="{TemplateBinding InputGestureText}" Foreground="$t2" Margin="28,0,0,0"/>
            <TextBlock Text="{Binding Header, RelativeSource={RelativeSource TemplatedParent}}" TextTrimming="CharacterEllipsis"/>
          </DockPanel>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property="InputGestureText" Value=""><Setter TargetName="k" Property="Visibility" Value="Collapsed"/></Trigger>
          <Trigger Property="IsHighlighted" Value="True"><Setter TargetName="b" Property="Background" Value="$hover"/></Trigger>
          <Trigger Property="IsEnabled" Value="False"><Setter TargetName="c" Property="Opacity" Value="0.5"/><Setter TargetName="b" Property="Background" Value="Transparent"/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value></Setter>
  </Style>
  <Style x:Key="{x:Static MenuItem.SeparatorStyleKey}" TargetType="Separator">
    <Setter Property="OverridesDefaultStyle" Value="True"/>
    <Setter Property="Focusable" Value="False"/>
    <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="Separator"><Border Height="1" Background="$line" Margin="10,5"/></ControlTemplate></Setter.Value></Setter>
  </Style>

  <Style TargetType="ComboBoxItem">
    <Setter Property="OverridesDefaultStyle" Value="True"/>
    <Setter Property="Foreground" Value="$t1"/>
    <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
    <Setter Property="Template"><Setter.Value>
      <ControlTemplate TargetType="ComboBoxItem">
        <Border x:Name="b" Background="Transparent" CornerRadius="6" Padding="8,6,12,7">
          <DockPanel>
            <Path x:Name="tick" DockPanel.Dock="Left" Data="M0,4 L3.5,7.5 L10,0.5" Stroke="$t1" StrokeThickness="1.6" StrokeStartLineCap="Round" StrokeEndLineCap="Round" StrokeLineJoin="Round" VerticalAlignment="Center" Margin="0,0,8,0" Visibility="Hidden"/>
            <TextBlock Text="{Binding Content, RelativeSource={RelativeSource TemplatedParent}}" TextTrimming="CharacterEllipsis"/>
          </DockPanel>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property="IsSelected" Value="True"><Setter TargetName="tick" Property="Visibility" Value="Visible"/></Trigger>
          <Trigger Property="IsHighlighted" Value="True"><Setter TargetName="b" Property="Background" Value="$hover"/></Trigger>
          <Trigger Property="IsEnabled" Value="False"><Setter TargetName="b" Property="Opacity" Value="0.4"/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value></Setter>
  </Style>
  <Style TargetType="ComboBox">
    <Setter Property="OverridesDefaultStyle" Value="True"/>
    <Setter Property="Foreground" Value="$t1"/>
    <Setter Property="FontFamily" Value="Segoe UI Variable Text, Segoe UI"/>
    <Setter Property="FontSize" Value="13"/>
    <Setter Property="Height" Value="34"/>
    <Setter Property="MaxDropDownHeight" Value="320"/>
    <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
    <Setter Property="Cursor" Value="Hand"/>
    <Setter Property="ScrollViewer.VerticalScrollBarVisibility" Value="Auto"/>
    <Setter Property="Template"><Setter.Value>
      <ControlTemplate TargetType="ComboBox">
        <Grid x:Name="all">
          <ToggleButton Focusable="False" ClickMode="Press" IsChecked="{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}">
            <ToggleButton.Template><ControlTemplate TargetType="ToggleButton"><Border Background="Transparent"/></ControlTemplate></ToggleButton.Template>
          </ToggleButton>
          <Border x:Name="box" IsHitTestVisible="False" Background="$field" BorderBrush="Transparent" BorderThickness="1.5" CornerRadius="10" Padding="10.5,0,10,0">
            <DockPanel>
              <Path DockPanel.Dock="Right" Data="M0,0 L4.5,4.5 L9,0" Stroke="$t2" StrokeThickness="1.5" StrokeStartLineCap="Round" StrokeEndLineCap="Round" StrokeLineJoin="Round" VerticalAlignment="Center" Margin="10,1,1,0"/>
              <TextBlock Text="{Binding SelectedItem.Content, RelativeSource={RelativeSource TemplatedParent}}" VerticalAlignment="Center" TextTrimming="CharacterEllipsis"/>
            </DockPanel>
          </Border>
          <Popup x:Name="PART_Popup" IsOpen="{TemplateBinding IsDropDownOpen}" Placement="Bottom" AllowsTransparency="True" Focusable="False" PopupAnimation="Fade" HorizontalOffset="-14" VerticalOffset="-9">
            <Grid>
              <Border Style="{StaticResource Shade}"/>
              <Border Style="{StaticResource Card}" Padding="5" MinWidth="{TemplateBinding ActualWidth}" MaxWidth="420" MaxHeight="{TemplateBinding MaxDropDownHeight}">
                <ScrollViewer Focusable="False" VerticalScrollBarVisibility="Auto">
                  <ItemsPresenter KeyboardNavigation.DirectionalNavigation="Contained"/>
                </ScrollViewer>
              </Border>
            </Grid>
          </Popup>
        </Grid>
        <ControlTemplate.Triggers>
          <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="box" Property="BorderBrush" Value="$line"/></Trigger>
          <Trigger Property="IsKeyboardFocusWithin" Value="True"><Setter TargetName="box" Property="BorderBrush" Value="$focus"/></Trigger>
          <Trigger Property="IsEnabled" Value="False"><Setter TargetName="all" Property="Opacity" Value="0.4"/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value></Setter>
  </Style>
</ResourceDictionary>
""";
}
