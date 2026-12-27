using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace T3Widget;

/// <summary>Makes the right-click menu match the widget's theme.</summary>
public static class MenuStyle
{
    private const string Xaml = """
        <ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
          <Style TargetType="ContextMenu">
            <Setter Property="HasDropShadow" Value="False"/>
            <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ContextMenu">
              <Border Background="{DynamicResource Surface}" BorderBrush="{DynamicResource Track}" BorderThickness="1" Padding="5">
                <ItemsPresenter/>
              </Border>
            </ControlTemplate></Setter.Value></Setter>
          </Style>
          <Style x:Key="{x:Static MenuItem.SeparatorStyleKey}" TargetType="Separator">
            <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="Separator">
              <Border Height="1" Background="{DynamicResource Track}" Margin="9,5"/>
            </ControlTemplate></Setter.Value></Setter>
          </Style>
          <Style TargetType="MenuItem">
            <Setter Property="Foreground" Value="{DynamicResource Ink}"/>
            <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="MenuItem">
              <Border x:Name="Row" Background="Transparent" CornerRadius="4" Padding="9,6">
                <Grid>
                  <Grid.ColumnDefinitions><ColumnDefinition Width="22"/><ColumnDefinition/><ColumnDefinition Width="22"/></Grid.ColumnDefinitions>
                  <Border x:Name="Check" Visibility="Hidden" Width="8" Height="8" CornerRadius="2" HorizontalAlignment="Left" Background="{DynamicResource Accent}"/>
                  <ContentPresenter Grid.Column="1" ContentSource="Header" VerticalAlignment="Center"/>
                  <Path x:Name="Arrow" Grid.Column="2" Visibility="Hidden" Data="M0,0 L4,4 L0,8" Stroke="{DynamicResource Soft}" StrokeThickness="1.5" HorizontalAlignment="Right" VerticalAlignment="Center"/>
                  <Popup x:Name="PART_Popup" Placement="Right" HorizontalOffset="8" VerticalOffset="-6" AllowsTransparency="True" Focusable="False"
                         IsOpen="{Binding IsSubmenuOpen, RelativeSource={RelativeSource TemplatedParent}}">
                    <Border Background="{DynamicResource Surface}" BorderBrush="{DynamicResource Track}" BorderThickness="1" Padding="5">
                      <ItemsPresenter/>
                    </Border>
                  </Popup>
                </Grid>
              </Border>
              <ControlTemplate.Triggers>
                <Trigger Property="IsHighlighted" Value="True"><Setter TargetName="Row" Property="Background" Value="{DynamicResource Raised}"/></Trigger>
                <Trigger Property="IsChecked" Value="True"><Setter TargetName="Check" Property="Visibility" Value="Visible"/></Trigger>
                <Trigger Property="HasItems" Value="True"><Setter TargetName="Arrow" Property="Visibility" Value="Visible"/></Trigger>
                <Trigger Property="IsEnabled" Value="False"><Setter Property="Foreground" Value="{DynamicResource Soft}"/></Trigger>
              </ControlTemplate.Triggers>
            </ControlTemplate></Setter.Value></Setter>
          </Style>
        </ResourceDictionary>
        """;

    public static void Apply(ContextMenu menu, Theme theme)
    {
        if (menu.Resources.MergedDictionaries.Count == 0)
        {
            var styles = (ResourceDictionary)XamlReader.Parse(Xaml);
            menu.Resources.MergedDictionaries.Add(styles);
            // A menu doesn't look inside its own resources for its own style.
            menu.Style = (Style)styles[typeof(ContextMenu)];
        }
        menu.Resources["Surface"] = new SolidColorBrush(theme.Surface);
        menu.Resources["Raised"] = new SolidColorBrush(theme.Raised);
        menu.Resources["Track"] = new SolidColorBrush(theme.Track);
        menu.Resources["Ink"] = new SolidColorBrush(theme.Ink);
        menu.Resources["Soft"] = new SolidColorBrush(theme.Soft);
        menu.Resources["Accent"] = new SolidColorBrush(theme.GaugeTo);
    }
}
