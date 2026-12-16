# FakeDemo launcher window. Same look as the FakeMimic menu (glass, CS2 gold, soft corners, springy
# motion), its own layout: one big Play button, the two choices people change often, everything else under the gear.
# Started by FakeDemo.exe (or FakeDemo.cmd). The work is done by fakedemo.ps1: 'play' runs as its own hidden process,
# so plugins still come out after CS2 closes even if this window is closed earlier.
$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
. (Join-Path $here "fakedemo.ps1")
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase, System.Windows.Forms

[xml]$xaml = @'
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="FakeDemo" Width="452" SizeToContent="Height" WindowStyle="None" AllowsTransparency="True"
        Background="Transparent" ResizeMode="NoResize" WindowStartupLocation="CenterScreen"
        FontFamily="Segoe UI" UseLayoutRounding="True" TextOptions.TextFormattingMode="Display">
  <Window.Resources>
    <SolidColorBrush x:Key="Gold" Color="#E4AE39"/>
    <SolidColorBrush x:Key="Text" Color="#E8E8EC"/>
    <SolidColorBrush x:Key="Dim" Color="#80FFFFFF"/>
    <BackEase x:Key="Spring" EasingMode="EaseOut" Amplitude="0.7"/>

    <!-- the one big action -->
    <Style x:Key="Play" TargetType="Button">
      <Setter Property="Cursor" Value="Hand"/>
      <Setter Property="Focusable" Value="False"/>
      <Setter Property="RenderTransformOrigin" Value="0.5,0.5"/>
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="Button">
            <Border x:Name="bg" CornerRadius="16" Background="#E4AE39" Padding="20,12">
              <Border.Effect><DropShadowEffect x:Name="glow" BlurRadius="24" ShadowDepth="0" Color="#E4AE39" Opacity="0.25"/></Border.Effect>
              <ContentPresenter HorizontalAlignment="Center"/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property="IsMouseOver" Value="True">
                <Setter TargetName="bg" Property="Background" Value="#F0BD4F"/>
                <Trigger.EnterActions><BeginStoryboard><Storyboard>
                  <DoubleAnimation Storyboard.TargetName="glow" Storyboard.TargetProperty="Opacity" To="0.55" Duration="0:0:0.25"/>
                </Storyboard></BeginStoryboard></Trigger.EnterActions>
                <Trigger.ExitActions><BeginStoryboard><Storyboard>
                  <DoubleAnimation Storyboard.TargetName="glow" Storyboard.TargetProperty="Opacity" To="0.25" Duration="0:0:0.25"/>
                </Storyboard></BeginStoryboard></Trigger.ExitActions>
              </Trigger>
              <Trigger Property="IsEnabled" Value="False">
                <Setter TargetName="bg" Property="Background" Value="#24E4AE39"/>
                <Setter TargetName="bg" Property="Effect" Value="{x:Null}"/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
      <Style.Triggers>
        <EventTrigger RoutedEvent="MouseEnter"><BeginStoryboard><Storyboard>
          <DoubleAnimation Storyboard.TargetProperty="RenderTransform.ScaleX" To="1.03" Duration="0:0:0.3" EasingFunction="{StaticResource Spring}"/>
          <DoubleAnimation Storyboard.TargetProperty="RenderTransform.ScaleY" To="1.03" Duration="0:0:0.3" EasingFunction="{StaticResource Spring}"/>
        </Storyboard></BeginStoryboard></EventTrigger>
        <EventTrigger RoutedEvent="MouseLeave"><BeginStoryboard><Storyboard>
          <DoubleAnimation Storyboard.TargetProperty="RenderTransform.ScaleX" To="1" Duration="0:0:0.3" EasingFunction="{StaticResource Spring}"/>
          <DoubleAnimation Storyboard.TargetProperty="RenderTransform.ScaleY" To="1" Duration="0:0:0.3" EasingFunction="{StaticResource Spring}"/>
        </Storyboard></BeginStoryboard></EventTrigger>
        <EventTrigger RoutedEvent="PreviewMouseLeftButtonDown"><BeginStoryboard><Storyboard>
          <DoubleAnimation Storyboard.TargetProperty="RenderTransform.ScaleX" To="0.97" Duration="0:0:0.06"/>
          <DoubleAnimation Storyboard.TargetProperty="RenderTransform.ScaleY" To="0.97" Duration="0:0:0.06"/>
        </Storyboard></BeginStoryboard></EventTrigger>
        <EventTrigger RoutedEvent="PreviewMouseLeftButtonUp"><BeginStoryboard><Storyboard>
          <DoubleAnimation Storyboard.TargetProperty="RenderTransform.ScaleX" To="1.03" Duration="0:0:0.3" EasingFunction="{StaticResource Spring}"/>
          <DoubleAnimation Storyboard.TargetProperty="RenderTransform.ScaleY" To="1.03" Duration="0:0:0.3" EasingFunction="{StaticResource Spring}"/>
        </Storyboard></BeginStoryboard></EventTrigger>
      </Style.Triggers>
    </Style>

    <!-- on / off switch: gold track, knob springs across -->
    <Style x:Key="Switch" TargetType="CheckBox">
      <Setter Property="Cursor" Value="Hand"/>
      <Setter Property="Focusable" Value="False"/>
      <Setter Property="VerticalAlignment" Value="Center"/>
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="CheckBox">
            <Border x:Name="track" Width="42" Height="24" CornerRadius="12" Background="#24FFFFFF">
              <Border x:Name="knob" Width="18" Height="18" CornerRadius="9" Background="White" HorizontalAlignment="Left" Margin="3,0,0,0">
                <Border.RenderTransform><TranslateTransform x:Name="pos"/></Border.RenderTransform>
                <Border.Effect><DropShadowEffect BlurRadius="6" ShadowDepth="1" Opacity="0.4"/></Border.Effect>
              </Border>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property="IsChecked" Value="True">
                <Setter TargetName="track" Property="Background" Value="#E4AE39"/>
                <Trigger.EnterActions><BeginStoryboard><Storyboard>
                  <DoubleAnimation Storyboard.TargetName="pos" Storyboard.TargetProperty="X" To="18" Duration="0:0:0.3" EasingFunction="{StaticResource Spring}"/>
                </Storyboard></BeginStoryboard></Trigger.EnterActions>
                <Trigger.ExitActions><BeginStoryboard><Storyboard>
                  <DoubleAnimation Storyboard.TargetName="pos" Storyboard.TargetProperty="X" To="0" Duration="0:0:0.3" EasingFunction="{StaticResource Spring}"/>
                </Storyboard></BeginStoryboard></Trigger.ExitActions>
              </Trigger>
              <Trigger Property="IsMouseOver" Value="True">
                <Setter TargetName="knob" Property="Background" Value="#FFD98A"/>
              </Trigger>
              <Trigger Property="IsEnabled" Value="False">
                <Setter Property="Opacity" Value="0.35"/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>

    <!-- one-click choice (map, account) -->
    <Style x:Key="Chip" TargetType="RadioButton">
      <Setter Property="Cursor" Value="Hand"/>
      <Setter Property="Focusable" Value="False"/>
      <Setter Property="Margin" Value="0,6,6,0"/>
      <Setter Property="Foreground" Value="{StaticResource Text}"/>
      <Setter Property="FontSize" Value="14"/>
      <Setter Property="RenderTransformOrigin" Value="0.5,0.5"/>
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="RadioButton">
            <Border x:Name="bg" CornerRadius="10" Background="#14FFFFFF" Padding="12,6">
              <ContentPresenter/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property="IsMouseOver" Value="True">
                <Setter TargetName="bg" Property="Background" Value="#38E4AE39"/>
              </Trigger>
              <Trigger Property="IsChecked" Value="True">
                <Setter TargetName="bg" Property="Background" Value="#E4AE39"/>
                <Setter Property="Foreground" Value="#11141A"/>
                <Setter Property="FontWeight" Value="SemiBold"/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
      <Style.Triggers>
        <EventTrigger RoutedEvent="Checked"><BeginStoryboard><Storyboard>
          <DoubleAnimation Storyboard.TargetProperty="RenderTransform.ScaleX" From="0.9" To="1" Duration="0:0:0.35" EasingFunction="{StaticResource Spring}"/>
          <DoubleAnimation Storyboard.TargetProperty="RenderTransform.ScaleY" From="0.9" To="1" Duration="0:0:0.35" EasingFunction="{StaticResource Spring}"/>
        </Storyboard></BeginStoryboard></EventTrigger>
      </Style.Triggers>
    </Style>

    <!-- small text action: footer links, Back -->
    <Style x:Key="Link" TargetType="Button">
      <Setter Property="Cursor" Value="Hand"/>
      <Setter Property="Focusable" Value="False"/>
      <Setter Property="Foreground" Value="{StaticResource Dim}"/>
      <Setter Property="FontSize" Value="13"/>
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="Button">
            <Border x:Name="bg" CornerRadius="9" Background="Transparent" Padding="10,6">
              <ContentPresenter/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property="IsMouseOver" Value="True">
                <Setter TargetName="bg" Property="Background" Value="#14FFFFFF"/>
                <Setter Property="Foreground" Value="#E4AE39"/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>

    <!-- small boxed action: Browse, remove plugins (red via Tag="danger") -->
    <Style x:Key="Small" TargetType="Button">
      <Setter Property="Cursor" Value="Hand"/>
      <Setter Property="Focusable" Value="False"/>
      <Setter Property="Foreground" Value="{StaticResource Text}"/>
      <Setter Property="FontSize" Value="13"/>
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="Button">
            <Border x:Name="bg" CornerRadius="10" Background="#14FFFFFF" Padding="12,7">
              <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property="IsMouseOver" Value="True">
                <Setter TargetName="bg" Property="Background" Value="#E4AE39"/>
                <Setter Property="Foreground" Value="#11141A"/>
              </Trigger>
              <Trigger Property="Tag" Value="danger">
                <Setter TargetName="bg" Property="Background" Value="#FF6A55"/>
                <Setter Property="Foreground" Value="#11141A"/>
                <Setter Property="FontWeight" Value="SemiBold"/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>

    <Style x:Key="Tool" TargetType="Button">
      <Setter Property="Width" Value="34"/>
      <Setter Property="Height" Value="34"/>
      <Setter Property="Margin" Value="6,0,0,0"/>
      <Setter Property="VerticalAlignment" Value="Top"/>
      <Setter Property="Cursor" Value="Hand"/>
      <Setter Property="Focusable" Value="False"/>
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="Button">
            <Border x:Name="bg" CornerRadius="10" Background="#14FFFFFF">
              <TextBlock x:Name="t" Text="{TemplateBinding Content}" FontSize="16" Foreground="#C0FFFFFF"
                         HorizontalAlignment="Center" VerticalAlignment="Center"/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property="IsMouseOver" Value="True">
                <Setter TargetName="bg" Property="Background" Value="#E4AE39"/>
                <Setter TargetName="t" Property="Foreground" Value="#11141A"/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>

    <Style x:Key="Field" TargetType="TextBox">
      <Setter Property="Foreground" Value="White"/>
      <Setter Property="CaretBrush" Value="#E4AE39"/>
      <Setter Property="SelectionBrush" Value="#E4AE39"/>
      <Setter Property="FontSize" Value="14"/>
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="TextBox">
            <Border x:Name="b" CornerRadius="10" Background="#14FFFFFF" BorderBrush="#00E4AE39" BorderThickness="1" Padding="10,7">
              <ScrollViewer x:Name="PART_ContentHost" VerticalAlignment="Center"/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property="IsKeyboardFocused" Value="True">
                <Setter TargetName="b" Property="BorderBrush" Value="#E4AE39"/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>

    <Style x:Key="ReadOnlyField" TargetType="TextBox" BasedOn="{StaticResource Field}">
      <Setter Property="IsReadOnly" Value="True"/>
    </Style>

    <Style x:Key="Card" TargetType="Border">
      <Setter Property="CornerRadius" Value="14"/>
      <Setter Property="Background" Value="#0DFFFFFF"/>
      <Setter Property="Padding" Value="14,12"/>
      <Setter Property="Margin" Value="0,10,0,0"/>
    </Style>
    <Style x:Key="Label" TargetType="TextBlock">
      <Setter Property="Foreground" Value="{StaticResource Text}"/>
      <Setter Property="FontSize" Value="15"/>
    </Style>
    <Style x:Key="Hint" TargetType="TextBlock">
      <Setter Property="Foreground" Value="{StaticResource Dim}"/>
      <Setter Property="FontSize" Value="12"/>
      <Setter Property="TextWrapping" Value="Wrap"/>
    </Style>
    <!-- a Hint line that can be selected and copied (errors) -->
    <Style x:Key="Msg" TargetType="TextBox">
      <Setter Property="Foreground" Value="{StaticResource Dim}"/>
      <Setter Property="FontSize" Value="12"/>
      <Setter Property="TextWrapping" Value="Wrap"/>
      <Setter Property="IsReadOnly" Value="True"/>
      <Setter Property="IsUndoEnabled" Value="False"/>
      <Setter Property="SelectionBrush" Value="#E4AE39"/>
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="TextBox"><ScrollViewer x:Name="PART_ContentHost" Background="Transparent"/></ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
    <Style x:Key="Caption" TargetType="TextBlock">
      <Setter Property="Foreground" Value="#B0FFFFFF"/>
      <Setter Property="FontSize" Value="12"/>
      <Setter Property="Margin" Value="2,12,0,4"/>
    </Style>
    <!-- thin scrollbar: just a soft thumb, no arrows -->
    <Style TargetType="ScrollBar">
      <Setter Property="Width" Value="6"/>
      <Setter Property="MinWidth" Value="6"/>
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="ScrollBar">
            <Track x:Name="PART_Track" IsDirectionReversed="True">
              <Track.Thumb>
                <Thumb>
                  <Thumb.Template>
                    <ControlTemplate TargetType="Thumb">
                      <Border x:Name="t" CornerRadius="3" Background="#30FFFFFF"/>
                      <ControlTemplate.Triggers>
                        <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="t" Property="Background" Value="#E4AE39"/></Trigger>
                      </ControlTemplate.Triggers>
                    </ControlTemplate>
                  </Thumb.Template>
                </Thumb>
              </Track.Thumb>
            </Track>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>

    <!-- a card you can click (the chosen map on the main screen) -->
    <Style x:Key="ClickCard" TargetType="Border" BasedOn="{StaticResource Card}">
      <Setter Property="Cursor" Value="Hand"/>
      <Style.Triggers>
        <Trigger Property="IsMouseOver" Value="True"><Setter Property="Background" Value="#1CE4AE39"/></Trigger>
      </Style.Triggers>
    </Style>

    <!-- a map in the picker: preview, title, map name; gold frame on hover and when chosen (Tag="on") -->
    <Style x:Key="Tile" TargetType="Button">
      <Setter Property="Width" Value="176"/>
      <Setter Property="Margin" Value="0,0,8,8"/>
      <Setter Property="Cursor" Value="Hand"/>
      <Setter Property="Focusable" Value="False"/>
      <Setter Property="RenderTransformOrigin" Value="0.5,0.5"/>
      <Setter Property="Template">
        <Setter.Value>
          <ControlTemplate TargetType="Button">
            <Border x:Name="bg" CornerRadius="12" Background="#0DFFFFFF" BorderBrush="Transparent" BorderThickness="1.5" Padding="6">
              <ContentPresenter/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property="IsMouseOver" Value="True">
                <Setter TargetName="bg" Property="Background" Value="#1CE4AE39"/>
                <Setter TargetName="bg" Property="BorderBrush" Value="#80E4AE39"/>
              </Trigger>
              <Trigger Property="Tag" Value="on">
                <Setter TargetName="bg" Property="BorderBrush" Value="#E4AE39"/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
  </Window.Resources>

  <Border x:Name="Panel" Margin="24" CornerRadius="20" Background="#F2161A22" BorderBrush="#2AFFFFFF" BorderThickness="1"
          Padding="18,18,18,12" Opacity="0">
    <Border.Effect><DropShadowEffect BlurRadius="40" ShadowDepth="12" Direction="270" Opacity="0.45" Color="Black"/></Border.Effect>
    <Border.RenderTransform><TranslateTransform x:Name="PanelShift" X="-40"/></Border.RenderTransform>
    <StackPanel>
      <DockPanel x:Name="Header" Margin="2,0,0,14" Background="Transparent">
        <Button x:Name="BtnClose" DockPanel.Dock="Right" Style="{StaticResource Tool}" Content="&#x2715;" ToolTip="Закрыть (Esc)"/>
        <Button x:Name="BtnMinimize" DockPanel.Dock="Right" Style="{StaticResource Tool}" Content="&#x2212;" ToolTip="Свернуть" AutomationProperties.Name="Свернуть"/>
        <Button x:Name="BtnGear" DockPanel.Dock="Right" Style="{StaticResource Tool}" Content="&#x2699;" ToolTip="Настройки"/>
        <StackPanel>
          <TextBlock x:Name="Brand" Foreground="{StaticResource Gold}" FontSize="11" FontWeight="Bold"/>
          <TextBlock x:Name="Title" Foreground="White" FontSize="24" FontWeight="Bold" Text="Fake demo"/>
        </StackPanel>
      </DockPanel>

      <!-- ===== main ===== -->
      <StackPanel x:Name="Main">
        <!-- the Grid slides in with the screen; the button keeps its own scale for the hover spring -->
        <Grid>
        <Button x:Name="BtnPlay" Style="{StaticResource Play}" ToolTip="Enter">
          <Button.RenderTransform><ScaleTransform/></Button.RenderTransform>
          <StackPanel>
            <TextBlock x:Name="PlayText" Text="Играть" FontSize="22" FontWeight="Bold" Foreground="#11141A" HorizontalAlignment="Center"/>
            <TextBlock x:Name="PlaySub" FontSize="12" Foreground="#B011141A" HorizontalAlignment="Center"/>
          </StackPanel>
        </Button>
        </Grid>

        <Border Style="{StaticResource Card}" Margin="0,14,0,0">
          <StackPanel>
            <DockPanel>
              <CheckBox x:Name="SwPlugins" DockPanel.Dock="Right" Style="{StaticResource Switch}"/>
              <StackPanel>
                <TextBlock Style="{StaticResource Label}" Text="Боты повторяют движения"/>
                <TextBlock x:Name="PluginsHint" Style="{StaticResource Hint}"/>
              </StackPanel>
            </DockPanel>
            <!-- modules: add-ons of FakeMimic, each with its own screen in menu H; off with the plugins -->
            <StackPanel x:Name="Modules" Margin="0,12,0,0">
              <Border Height="1" Background="#1CFFFFFF" Margin="0,0,0,10"/>
              <TextBlock Style="{StaticResource Hint}" Text="МОДУЛИ" FontSize="10" Margin="0,0,0,8"/>
              <DockPanel>
                <CheckBox x:Name="SwDirector" DockPanel.Dock="Right" Style="{StaticResource Switch}"/>
                <StackPanel>
                  <TextBlock Style="{StaticResource Label}" Text="Журнал демок"/>
                  <TextBlock Style="{StaticResource Hint}" Text="Demos в меню H: оценки, превью, просмотр"/>
                </StackPanel>
              </DockPanel>
              <DockPanel Margin="0,12,0,0">
                <CheckBox x:Name="SwWallhack" DockPanel.Dock="Right" Style="{StaticResource Switch}"/>
                <StackPanel>
                  <TextBlock Style="{StaticResource Label}" Text="Wallhack"/>
                  <TextBlock Style="{StaticResource Hint}" Text="боты и их пути сквозь стены, клавиша J"/>
                </StackPanel>
              </DockPanel>
            </StackPanel>
          </StackPanel>
        </Border>


        <Border x:Name="MapCard" Style="{StaticResource ClickCard}" Padding="10" ToolTip="Выбрать карту из мастерской">
          <DockPanel>
            <Button x:Name="BtnMapClear" DockPanel.Dock="Right" Style="{StaticResource Tool}" Content="&#x2715;" Width="30" Height="30"
                    VerticalAlignment="Center" ToolTip="Без карты: главное меню"/>
            <Border x:Name="MapThumb" Width="80" Height="45" CornerRadius="8" Background="#14FFFFFF" Margin="0,0,12,0">
              <TextBlock x:Name="MapGlyph" Text="&#x2630;" FontSize="18" Foreground="#80FFFFFF" HorizontalAlignment="Center" VerticalAlignment="Center"/>
            </Border>
            <StackPanel VerticalAlignment="Center">
              <TextBlock x:Name="MapTitle" Style="{StaticResource Label}" TextTrimming="CharacterEllipsis"/>
              <TextBlock x:Name="MapHint" Style="{StaticResource Hint}" TextTrimming="CharacterEllipsis" TextWrapping="NoWrap"/>
            </StackPanel>
          </DockPanel>
        </Border>

        <Border x:Name="ModsCard" Style="{StaticResource ClickCard}" Padding="10" ToolTip="Моды из мастерской: оружие, модели, звуки на любой карте">
          <DockPanel>
            <Button x:Name="BtnModsClear" DockPanel.Dock="Right" Style="{StaticResource Tool}" Content="&#x2715;" Width="30" Height="30"
                    VerticalAlignment="Center" ToolTip="Без модов"/>
            <Border x:Name="ModsThumb" Width="80" Height="45" CornerRadius="8" Background="#14FFFFFF" Margin="0,0,12,0">
              <TextBlock x:Name="ModsGlyph" Text="&#x2726;" FontSize="18" Foreground="#80FFFFFF" HorizontalAlignment="Center" VerticalAlignment="Center"/>
            </Border>
            <StackPanel VerticalAlignment="Center">
              <TextBlock x:Name="ModsTitle" Style="{StaticResource Label}" TextTrimming="CharacterEllipsis"/>
              <TextBlock x:Name="ModsHint" Style="{StaticResource Hint}" TextTrimming="CharacterEllipsis" TextWrapping="NoWrap"/>
            </StackPanel>
          </DockPanel>
        </Border>

        <Border x:Name="TakesCard" Style="{StaticResource ClickCard}" Padding="12,10" ToolTip="Все демки: смотреть, оценивать, переименовывать, удалять">
          <DockPanel>
            <TextBlock DockPanel.Dock="Right" Text="&#x203A;" FontSize="22" Foreground="#80FFFFFF" VerticalAlignment="Center"/>
            <StackPanel VerticalAlignment="Center">
              <TextBlock Style="{StaticResource Label}" Text="Демки"/>
              <TextBlock x:Name="TakesHint" Style="{StaticResource Hint}" TextTrimming="CharacterEllipsis" TextWrapping="NoWrap"/>
            </StackPanel>
          </DockPanel>
        </Border>

        <Border x:Name="StatusCard" Style="{StaticResource Card}" Margin="0,14,0,0">
          <DockPanel>
            <Button x:Name="BtnOff" DockPanel.Dock="Right" Style="{StaticResource Small}" Tag="danger" Content="Снять плагины"
                    Margin="10,0,0,0" VerticalAlignment="Center" Visibility="Collapsed"/>
            <Ellipse x:Name="Dot" Width="9" Height="9" Margin="0,5,10,0" VerticalAlignment="Top" Fill="#5BD08A"/>
            <StackPanel>
              <TextBlock x:Name="StatusText" Foreground="{StaticResource Text}" FontSize="13" TextWrapping="Wrap"/>
              <TextBox x:Name="LogText" Style="{StaticResource Msg}" Margin="0,3,0,0" Visibility="Collapsed"/>
            </StackPanel>
          </DockPanel>
        </Border>

        <DockPanel Margin="-6,8,-6,0">
          <Button x:Name="BtnUpdate" DockPanel.Dock="Right" Style="{StaticResource Link}" Content="Проверить обновления"/>
          <Button x:Name="BtnReport" DockPanel.Dock="Right" Style="{StaticResource Link}" Content="Отчёт об ошибке" ToolTip="Журналы, версии и дампы вылета одним архивом на рабочий стол: его и присылай"/>
          <Button x:Name="BtnFolder" Style="{StaticResource Link}" Content="Папка записей" HorizontalAlignment="Left"/>
        </DockPanel>
      </StackPanel>

      <!-- ===== map picker: two folders, search over both ===== -->
      <StackPanel x:Name="Picker" Visibility="Collapsed">
        <StackPanel Orientation="Horizontal" Margin="0,-6,0,10">
          <RadioButton x:Name="TabOfficial" Style="{StaticResource Chip}" GroupName="tab"><RadioButton.RenderTransform><ScaleTransform/></RadioButton.RenderTransform></RadioButton>
          <RadioButton x:Name="TabWorkshop" Style="{StaticResource Chip}" GroupName="tab"><RadioButton.RenderTransform><ScaleTransform/></RadioButton.RenderTransform></RadioButton>
        </StackPanel>
        <Grid>
          <TextBox x:Name="TbSearch" Style="{StaticResource Field}"/>
          <TextBlock x:Name="SearchHint" Text="&#x2315;  Поиск по названию" IsHitTestVisible="False" Foreground="#60FFFFFF"
                     FontSize="14" Margin="12,0,0,0" VerticalAlignment="Center"/>
        </Grid>
        <ScrollViewer x:Name="PickScroll" Margin="0,10,-8,0" Height="430" VerticalScrollBarVisibility="Auto" Focusable="False">
          <StackPanel>
            <WrapPanel x:Name="PickOfficial"/>
            <WrapPanel x:Name="PickWorkshop" Visibility="Collapsed"/>
          </StackPanel>
        </ScrollViewer>
        <TextBlock x:Name="PickEmpty" Style="{StaticResource Hint}" Margin="2,4,0,0" Visibility="Collapsed"/>
        <DockPanel Margin="-6,8,-6,0">
          <Button x:Name="BtnWorkshop" DockPanel.Dock="Right" Style="{StaticResource Link}" Content="Открыть мастерскую"/>
          <Button x:Name="BtnPickBack" Style="{StaticResource Link}" Content="&#x2190; Назад" HorizontalAlignment="Left"/>
        </DockPanel>
      </StackPanel>

      <!-- ===== mods: subscribed workshop items that are not maps, each with a switch ===== -->
      <StackPanel x:Name="Mods" Visibility="Collapsed">
        <Grid>
          <TextBox x:Name="TbModSearch" Style="{StaticResource Field}"/>
          <TextBlock x:Name="ModSearchHint" Text="&#x2315;  Поиск по модам" IsHitTestVisible="False" Foreground="#60FFFFFF"
                     FontSize="14" Margin="12,0,0,0" VerticalAlignment="Center"/>
        </Grid>
        <ScrollViewer x:Name="ModScroll" Margin="0,10,-8,0" MaxHeight="430" VerticalScrollBarVisibility="Auto" Focusable="False">
          <StackPanel x:Name="ModList" Margin="0,0,8,0"/>
        </ScrollViewer>
        <TextBlock x:Name="ModEmpty" Style="{StaticResource Hint}" Margin="2,4,0,0" TextWrapping="Wrap" Visibility="Collapsed"/>
        <TextBlock Style="{StaticResource Hint}" Margin="2,10,0,0" TextWrapping="Wrap"
                   Text="включённые моды загружаются вместе с выбранной картой: официальной или из мастерской"/>
        <DockPanel Margin="-6,8,-6,0">
          <Button x:Name="BtnModWorkshop" DockPanel.Dock="Right" Style="{StaticResource Link}" Content="Найти моды в мастерской"/>
          <Button x:Name="BtnModsBack" Style="{StaticResource Link}" Content="&#x2190; Назад" HorizontalAlignment="Left"/>
        </DockPanel>
      </StackPanel>

      <!-- ===== takes: every take of every map and folder ===== -->
      <StackPanel x:Name="Takes" Visibility="Collapsed">
        <StackPanel Orientation="Horizontal" Margin="0,-6,0,6">
          <RadioButton x:Name="TkNew" Style="{StaticResource Chip}" GroupName="tsort" Content="Новые"><RadioButton.RenderTransform><ScaleTransform/></RadioButton.RenderTransform></RadioButton>
          <RadioButton x:Name="TkStars" Style="{StaticResource Chip}" GroupName="tsort" Content="&#x2605; Лучшие"><RadioButton.RenderTransform><ScaleTransform/></RadioButton.RenderTransform></RadioButton>
        </StackPanel>
        <StackPanel Orientation="Horizontal" Margin="0,0,0,10">
          <RadioButton x:Name="TkAll" Style="{StaticResource Chip}" GroupName="tflt" Content="Все"><RadioButton.RenderTransform><ScaleTransform/></RadioButton.RenderTransform></RadioButton>
          <RadioButton x:Name="TkTop" Style="{StaticResource Chip}" GroupName="tflt" Content="&#x2605;4+"><RadioButton.RenderTransform><ScaleTransform/></RadioButton.RenderTransform></RadioButton>
          <RadioButton x:Name="TkNone" Style="{StaticResource Chip}" GroupName="tflt" Content="Без оценки"><RadioButton.RenderTransform><ScaleTransform/></RadioButton.RenderTransform></RadioButton>
          <RadioButton x:Name="TkGone" Style="{StaticResource Chip}" GroupName="tflt" Content="Без файла"><RadioButton.RenderTransform><ScaleTransform/></RadioButton.RenderTransform></RadioButton>
        </StackPanel>
        <Grid>
          <TextBox x:Name="TkSearch" Style="{StaticResource Field}"/>
          <TextBlock x:Name="TkSearchHint" Text="&#x2315;  Демка, карта, папка, бот, заметка" IsHitTestVisible="False" Foreground="#60FFFFFF"
                     FontSize="14" Margin="12,0,0,0" VerticalAlignment="Center"/>
        </Grid>
        <ItemsControl x:Name="TkList" Margin="0,10,-8,0" Height="430" Focusable="False"
                      VirtualizingPanel.IsVirtualizing="True" VirtualizingPanel.ScrollUnit="Pixel">
          <ItemsControl.Template>
            <ControlTemplate TargetType="ItemsControl">
              <ScrollViewer x:Name="TkScroll" VerticalScrollBarVisibility="Auto" CanContentScroll="True" Focusable="False">
                <ItemsPresenter Margin="0,0,8,0"/>
              </ScrollViewer>
            </ControlTemplate>
          </ItemsControl.Template>
          <ItemsControl.ItemsPanel>
            <ItemsPanelTemplate><VirtualizingStackPanel/></ItemsPanelTemplate>
          </ItemsControl.ItemsPanel>
        </ItemsControl>
        <TextBlock x:Name="TkEmpty" Style="{StaticResource Hint}" Margin="2,4,0,0" TextWrapping="Wrap" Visibility="Collapsed"/>
        <TextBox x:Name="TkMsg" Style="{StaticResource Msg}" Margin="2,6,0,0" Visibility="Collapsed"/>
        <DockPanel Margin="-6,8,-6,0">
          <TextBlock x:Name="TkTotal" DockPanel.Dock="Right" Style="{StaticResource Hint}" VerticalAlignment="Center" Margin="0,0,6,0"/>
          <Button x:Name="BtnTkBack" Style="{StaticResource Link}" Content="&#x2190; Назад" HorizontalAlignment="Left"/>
        </DockPanel>
      </StackPanel>

      <!-- ===== keys: one key per fake-mode action ===== -->
      <StackPanel x:Name="Keys" Visibility="Collapsed">
        <TextBlock Style="{StaticResource Hint}" TextWrapping="Wrap" Margin="2,-6,0,8"
                   Text="Нажми на клавишу действия, потом нужную клавишу. Правая кнопка мыши — без клавиши. Работает с следующего запуска через «Играть»; в обычной игре твои бинды возвращаются сами."/>
        <ScrollViewer x:Name="KyScroll" Height="480" VerticalScrollBarVisibility="Auto" Focusable="False" Margin="0,0,-8,0">
          <StackPanel x:Name="KyList" Margin="0,0,8,0"/>
        </ScrollViewer>
        <TextBlock x:Name="KyMsg" Style="{StaticResource Hint}" Margin="2,6,0,0" TextWrapping="Wrap"/>
        <DockPanel Margin="-6,6,-6,0">
          <Button x:Name="BtnKyReset" DockPanel.Dock="Right" Style="{StaticResource Link}" Content="Всё по умолчанию"/>
          <Button x:Name="BtnKyBack" Style="{StaticResource Link}" Content="&#x2190; Назад" HorizontalAlignment="Left"/>
        </DockPanel>
      </StackPanel>

      <!-- ===== settings ===== -->
      <StackPanel x:Name="Settings" Visibility="Collapsed">
        <StackPanel Orientation="Horizontal" Margin="0,-6,0,10">
          <RadioButton x:Name="SetGame" Style="{StaticResource Chip}" GroupName="settab" Content="Игра"><RadioButton.RenderTransform><ScaleTransform/></RadioButton.RenderTransform></RadioButton>
          <RadioButton x:Name="SetFake" Style="{StaticResource Chip}" GroupName="settab" Content="Fake"><RadioButton.RenderTransform><ScaleTransform/></RadioButton.RenderTransform></RadioButton>
          <RadioButton x:Name="SetHlae" Style="{StaticResource Chip}" GroupName="settab" Content="HLAE"><RadioButton.RenderTransform><ScaleTransform/></RadioButton.RenderTransform></RadioButton>
        </StackPanel>

        <!-- game: where it is, whose binds, how it starts -->
        <StackPanel x:Name="PageGame">
          <TextBlock Style="{StaticResource Caption}" Text="Папка CS2" Margin="2,0,0,4"/>
          <DockPanel>
            <Button x:Name="BtnBrowse" DockPanel.Dock="Right" Style="{StaticResource Small}" Content="Обзор" Margin="8,0,0,0"/>
            <TextBox x:Name="TbCs2" Style="{StaticResource ReadOnlyField}"/>
          </DockPanel>

          <TextBlock Style="{StaticResource Caption}" Text="Аккаунт Steam (бинды для unfake, права в плагинах)"/>
          <WrapPanel x:Name="Accounts" Margin="0,-6,0,0"/>

          <TextBlock Style="{StaticResource Caption}" Text="Свои параметры запуска"/>
          <TextBox x:Name="TbOptions" Style="{StaticResource Field}"/>
          <TextBlock Style="{StaticResource Hint}" Margin="2,4,0,0" Text="-insecure добавляется всегда: FakeDemo не для игры с VAC"/>

          <Border Style="{StaticResource Card}" Margin="0,12,0,0">
            <DockPanel>
              <CheckBox x:Name="SwExecFd" DockPanel.Dock="Right" Style="{StaticResource Switch}"/>
              <StackPanel>
                <TextBlock Style="{StaticResource Label}" Text="exec fd при запуске"/>
                <TextBlock Style="{StaticResource Hint}" Text="GOTV и режим custom включаются сразу, в главном меню"/>
              </StackPanel>
            </DockPanel>
          </Border>
          <Button x:Name="BtnShortcut" Margin="-6,10,0,0" HorizontalAlignment="Left" Style="{StaticResource Link}" Content="Ярлык FakeDemo на рабочий стол"/>
        </StackPanel>

        <!-- fake mode: keys and configs -->
        <StackPanel x:Name="PageFake" Visibility="Collapsed">
          <Border x:Name="KeysCard" Style="{StaticResource ClickCard}" Padding="12,10">
            <DockPanel>
              <TextBlock DockPanel.Dock="Right" Text="&#x203A;" FontSize="22" Foreground="#80FFFFFF" VerticalAlignment="Center"/>
              <StackPanel>
                <TextBlock Style="{StaticResource Label}" Text="Клавиши fake-режима"/>
                <TextBlock x:Name="KeysHint" Style="{StaticResource Hint}"/>
              </StackPanel>
            </DockPanel>
          </Border>

          <Border x:Name="CfgCard" Style="{StaticResource ClickCard}" Margin="0,8,0,0" Padding="12,10">
            <DockPanel>
              <TextBlock DockPanel.Dock="Right" Text="&#x203A;" FontSize="22" Foreground="#80FFFFFF" VerticalAlignment="Center"/>
              <StackPanel>
                <TextBlock Style="{StaticResource Label}" Text="Fake-конфиги"/>
                <TextBlock x:Name="CfgHint" Style="{StaticResource Hint}" TextWrapping="Wrap"/>
              </StackPanel>
            </DockPanel>
          </Border>
          <Button x:Name="BtnBinds" Margin="-6,10,0,0" HorizontalAlignment="Left" Style="{StaticResource Link}" Content="Обновить бинды для unfake"/>
        </StackPanel>

        <!-- HLAE: the switch, the rest only when it is on -->
        <StackPanel x:Name="PageHlae" Visibility="Collapsed">
          <Border Style="{StaticResource Card}">
            <DockPanel>
              <CheckBox x:Name="SwHlae" DockPanel.Dock="Right" Style="{StaticResource Switch}"/>
              <StackPanel>
                <TextBlock Style="{StaticResource Label}" Text="Запуск через HLAE"/>
                <TextBlock x:Name="HlaeHint" Style="{StaticResource Hint}" TextWrapping="Wrap"/>
              </StackPanel>
            </DockPanel>
          </Border>

          <!-- outside HlaeMore: the switch is off until HLAE is found, and this is how it gets found -->
          <TextBlock Style="{StaticResource Caption}" Text="Папка HLAE"/>
          <DockPanel>
            <Button x:Name="BtnHlaeDir" DockPanel.Dock="Right" Style="{StaticResource Small}" Content="Обзор" Margin="8,0,0,0"/>
            <TextBox x:Name="TbHlae" Style="{StaticResource ReadOnlyField}"/>
          </DockPanel>

          <StackPanel x:Name="HlaeMore">
            <TextBlock Style="{StaticResource Caption}" Text="Папка записи (V3 включается в демке сам, клавиши — fehelp)"/>
            <DockPanel>
              <Button x:Name="BtnRecDir" DockPanel.Dock="Right" Style="{StaticResource Small}" Content="Обзор" Margin="8,0,0,0"/>
              <TextBox x:Name="TbRecDir" Style="{StaticResource ReadOnlyField}"/>
            </DockPanel>

            <Border x:Name="HlaeCfgCard" Style="{StaticResource ClickCard}" Margin="0,12,0,0" Padding="12,10">
              <DockPanel>
                <TextBlock DockPanel.Dock="Right" Text="&#x203A;" FontSize="22" Foreground="#80FFFFFF" VerticalAlignment="Center"/>
                <StackPanel>
                  <TextBlock Style="{StaticResource Label}" Text="HLAE-конфиги"/>
                  <TextBlock x:Name="HlaeCfgHint" Style="{StaticResource Hint}" TextWrapping="Wrap"/>
                </StackPanel>
              </DockPanel>
            </Border>
          </StackPanel>

          <Grid>
            <Grid.ColumnDefinitions><ColumnDefinition Width="118"/><ColumnDefinition/></Grid.ColumnDefinitions>
            <TextBlock Style="{StaticResource Caption}" Text="Порт netcon"/>
            <TextBlock Grid.Column="1" Style="{StaticResource Caption}" Text="Пароль"/>
          </Grid>
          <Grid>
            <Grid.ColumnDefinitions><ColumnDefinition Width="110"/><ColumnDefinition Width="8"/><ColumnDefinition/></Grid.ColumnDefinitions>
            <TextBox x:Name="TbPort" Style="{StaticResource Field}"/>
            <TextBox x:Name="TbPass" Grid.Column="2" Style="{StaticResource Field}"/>
          </Grid>
          <TextBlock Style="{StaticResource Hint}" Margin="2,4,0,0" Text="для HLAE-инструментов; порт 0 = выключено"/>
        </StackPanel>

        <Button x:Name="BtnBack" Margin="-6,10,0,0" Style="{StaticResource Link}" Content="&#x2190; Назад" HorizontalAlignment="Left"/>
      </StackPanel>
    </StackPanel>
  </Border>
</Window>
'@

$win = [Windows.Markup.XamlReader]::Load((New-Object System.Xml.XmlNodeReader $xaml))
function El([string]$n) { $win.FindName($n) }
$gold = $win.Resources["Gold"]

$script:s = Load-Settings
$script:accounts = @(try { Steam-Accounts } catch { })
$script:proc = $null        # running 'fakedemo.ps1 play'
$script:minimizeAfterLaunchUntil = $null
$script:updProc = $null     # running 'fakedemo.ps1 update'
$script:update = $null      # newer release found by the background check
$script:loading = $true     # controls are being filled: their change events are not user choices
$script:tiles = @{}         # picker tile button -> map, thumbnail
$script:prevProc = $null    # running 'fakedemo.ps1 previews'
$script:reportEndpoint = Report-Endpoint
$script:reportArchive = $null
$script:reportUpload = $null
if ($script:reportEndpoint) {
  (El "BtnReport").ToolTip = "Сохранить архив на рабочем столе и предложить отправить сводку разработчику"
}

(El "Brand").Text = "F A K E D E M O    $Version"

function Save { if (-not $script:loading) { Save-Settings $script:s } }

# ---------------- animation ----------------

function Anim([double]$from, [double]$to, [int]$ms, [int]$delay = 0, [double]$bounce = 0) {
  $a = New-Object Windows.Media.Animation.DoubleAnimation
  $a.From = $from; $a.To = $to
  $a.Duration = New-Object Windows.Duration ([TimeSpan]::FromMilliseconds($ms))
  $a.BeginTime = [TimeSpan]::FromMilliseconds($delay)
  if ($bounce) { $e = New-Object Windows.Media.Animation.BackEase; $e.EasingMode = "EaseOut"; $e.Amplitude = $bounce; $a.EasingFunction = $e }
  $a
}

# blocks of a screen arrive one after another with a little bounce, like the FakeMimic menu rows
function Animate-In($panel, [int]$step = 40, [int]$cap = 99) {
  $i = 0
  foreach ($c in $panel.Children) {
    if ($c.Visibility -ne "Visible") { continue }
    if (-not ($c.RenderTransform -is [Windows.Media.TranslateTransform])) { $c.RenderTransform = New-Object Windows.Media.TranslateTransform }
    # hidden and shifted until its own turn comes. The previous entrance still holds 1 / 0 and a new
    # delayed animation would keep showing that snapshot, so it is removed first; then the base value shows
    $c.BeginAnimation([Windows.UIElement]::OpacityProperty, $null)
    $c.RenderTransform.BeginAnimation([Windows.Media.TranslateTransform]::XProperty, $null)
    $c.Opacity = 0; $c.RenderTransform.X = -30
    $delay = $step * [Math]::Min($i, $cap)
    $c.BeginAnimation([Windows.UIElement]::OpacityProperty, (Anim 0 1 220 $delay))
    $c.RenderTransform.BeginAnimation([Windows.Media.TranslateTransform]::XProperty, (Anim -30 0 380 $delay 0.6))
    $i++
  }
}

# ---------------- filling ----------------

function Add-Chip($panel, [string]$group, [string]$text, [string]$value, [bool]$checked) {
  $c = New-Object Windows.Controls.RadioButton
  $c.Style = $win.Resources["Chip"]; $c.GroupName = $group
  $c.RenderTransform = New-Object Windows.Media.ScaleTransform   # before IsChecked: Checked animates its scale
  $c.Content = $text; $c.Tag = $value; $c.IsChecked = $checked
  [void]$panel.Children.Add($c)
  $c
}

function Fill-Accounts {
  $p = El "Accounts"; $p.Children.Clear()
  $cur = (Pick-AccountSafe).Id
  foreach ($a in $script:accounts) {
    $c = Add-Chip $p "acc" $a.Name $a.Id ($a.Id -eq $cur)
    # only a click is a choice: the chip checked while the list fills is the automatic account and stays unsaved
    $c.Add_Checked({ param($sender) if (-not $script:loading) { $script:s.SteamAccount = $sender.Tag; Save } })
  }
  if (-not $script:accounts) {
    $t = New-Object Windows.Controls.TextBlock
    $t.Style = $win.Resources["Hint"]; $t.Text = "Не найдено: запусти CS2 один раз обычным способом"
    [void]$p.Children.Add($t)
  }
}

function Pick-AccountSafe { try { Pick-Account $script:s } catch { [pscustomobject]@{ Id = "" } } }

function Load-Controls {
  $script:loading = $true
  $s = $script:s
  (El "SwPlugins").IsChecked = [bool]$s.Plugins
  (El "SwDirector").IsChecked = [bool]$s.FakeDirector
  (El "SwWallhack").IsChecked = [bool]$s.FakeWallhack
  (El "SwExecFd").IsChecked = [bool]$s.ExecFd
  (El "SwHlae").IsChecked = [bool]$s.Hlae
  Update-HlaeHint
  (El "TbCs2").Text = $s.Cs2Path
  (El "TbOptions").Text = $s.LaunchOptions
  (El "TbRecDir").Text = Hlae-RecDir $s
  (El "TbPort").Text = [string]$s.NetconPort
  (El "TbPass").Text = $s.NetconPassword
  Fill-Accounts
  $script:loading = $false
  Update-Summary
}

function Update-HlaeHint {
  $h = Find-Hlae $script:s
  (El "SwHlae").IsEnabled = [bool]$h -or [bool]$script:s.Hlae
  (El "HlaeHint").Text = $(if ($h) { "игра и демки с HLAE (mirv_streams для слоёв), всегда с -insecure" }
    else { "HLAE не найден: укажи его папку ниже или поставь с advancedfx.org" })
  (El "TbHlae").Text = $(if ($h) { Split-Path $h } else { "" })
  # the recording folder and HLAE configs only matter with HLAE on
  (El "HlaeMore").Visibility = $(if ($script:s.Hlae) { "Visible" } else { "Collapsed" })
}

# what Play will do, in one line under the button
function Update-Summary {
  $s = $script:s
  (El "SwDirector").IsEnabled = [bool]$s.Plugins
  (El "SwWallhack").IsEnabled = [bool]$s.Plugins
  (El "Modules").Opacity = $(if ($s.Plugins) { 1 } else { 0.45 })
  (El "PluginsHint").Text = if ($s.Plugins) { "FakeMimic, игра запускается с -insecure" } else { "выкл: только конфиги, игра всё равно с -insecure" }
  $where = if ($s.MapId) { $s.MapTitle } else { "главное меню" }
  $mods = @(Chosen-Mods)
  (El "PlaySub").Text = "$where · $(if ($s.Plugins) { 'с плагинами' } else { 'только конфиги' })$(if ($s.Hlae) { ' · через HLAE' })" +
    $(if ($mods.Count -eq 1) { " · мод $($mods[0].Title)" } elseif ($mods.Count) { " · модов: $($mods.Count)" } else { "" })
  Update-MapCard
  Update-ModsCard
}

$Screens = [ordered]@{ "main" = @("Main", "Fake demo"); "settings" = @("Settings", "Настройки"); "picker" = @("Picker", "Карта"); "mods" = @("Mods", "Моды"); "takes" = @("Takes", "Демки"); "binds" = @("Keys", "Клавиши") }   # not "keys": that name would hide $Screens.Keys

function Show-Screen([string]$name) {
  foreach ($k in $Screens.Keys) { (El $Screens[$k][0]).Visibility = $(if ($k -eq $name) { "Visible" } else { "Collapsed" }) }
  (El "Title").Text = $Screens[$name][1]
  Animate-In (El $Screens[$name][0])
  if ($name -eq "picker") { Animate-In (Pick-List) 25 8 }
  if ($name -eq "mods") { Animate-In (El "ModList") 25 8 }
  if ($name -eq "main") { Update-TakesCard }
  if ($name -eq "settings") { Update-KeysCard }
  if ($name -eq "binds") { Animate-In (El "KyList") 25 8 }
}

function Screen { foreach ($k in $Screens.Keys) { if ((El $Screens[$k][0]).Visibility -eq "Visible") { return $k } } }

# ---------------- maps ----------------

# a picture as a brush that fills a rounded Border; decoded small once, then reused
$script:brushes = @{}
function Image-Brush([string]$path) {
  if ($script:brushes[$path]) { return $script:brushes[$path] }
  if (-not (Test-Path $path)) { return $null }
  try {
    $bi = New-Object Windows.Media.Imaging.BitmapImage
    $bi.BeginInit()
    $bi.UriSource = New-Object Uri $path
    $bi.CacheOption = "OnLoad"; $bi.CreateOptions = "IgnoreImageCache"; $bi.DecodePixelWidth = 360
    $bi.EndInit(); $bi.Freeze()
    $b = New-Object Windows.Media.ImageBrush $bi
    $b.Stretch = "UniformToFill"; $b.Freeze()
    $script:brushes[$path] = $b
    $b
  } catch { $null }
}

function Preview-Path([string]$kind, [string]$id) {
  if ($kind -eq "workshop") { Join-Path $Data "ws\$id.img" } else { Join-Path $Data "maps\$id.png" }
}

function Update-MapCard {
  $s = $script:s
  $chosen = [bool]$s.MapId
  (El "MapTitle").Text = $(if ($chosen) { $s.MapTitle } else { "Главное меню" })
  (El "MapHint").Text = if (-not $chosen) { "нажми, чтобы выбрать карту" }
                        elseif ($s.MapKind -eq "workshop") { "сразу на карту из мастерской" } else { "сразу на карту · $($s.MapId)" }
  (El "BtnMapClear").Visibility = $(if ($chosen) { "Visible" } else { "Collapsed" })
  $brush = if ($chosen) { Image-Brush (Preview-Path $s.MapKind $s.MapId) } else { $null }
  (El "MapThumb").Background = $(if ($brush) { $brush } else { "#14FFFFFF" })
  (El "MapGlyph").Visibility = $(if ($brush) { "Collapsed" } else { "Visible" })
  (El "MapGlyph").Text = $(if ($chosen) { [char]0x25A6 } else { [char]0x2630 })
}

function Choose-Map($m) {
  $script:s.MapKind = $(if ($m) { $m.Kind } else { "" })
  $script:s.MapId = $(if ($m) { $m.Id } else { "" })
  $script:s.MapTitle = $(if ($m) { $m.Title } else { "" })
  Save; Update-Summary
}

# one tile: preview (or the map name until it arrives), title, console name
function New-Tile($m) {
  $b = New-Object Windows.Controls.Button
  $b.Style = $win.Resources["Tile"]
  $b.RenderTransform = New-Object Windows.Media.TranslateTransform
  $sp = New-Object Windows.Controls.StackPanel
  $thumb = New-Object Windows.Controls.Border
  $thumb.Height = 92; $thumb.CornerRadius = 8; $thumb.Background = "#14FFFFFF"
  $glyph = New-Object Windows.Controls.TextBlock
  $glyph.Foreground = "#60FFFFFF"; $glyph.FontSize = 12; $glyph.HorizontalAlignment = "Center"; $glyph.VerticalAlignment = "Center"
  $glyph.Text = $(if ($m) { $m.Map } else { [string][char]0x2630 })
  if (-not $m) { $glyph.FontSize = 26 }
  $thumb.Child = $glyph
  $t = New-Object Windows.Controls.TextBlock
  $t.Text = $(if ($m) { $m.Title } else { "Главное меню" }); $t.Foreground = "#E8E8EC"; $t.FontSize = 13
  $t.Margin = "2,7,2,0"; $t.TextTrimming = "CharacterEllipsis"
  $h = New-Object Windows.Controls.TextBlock
  $h.Text = $(if ($m) { $m.Map } else { "без карты" }); $h.Foreground = "#70FFFFFF"; $h.FontSize = 11
  $h.Margin = "2,1,2,1"; $h.TextTrimming = "CharacterEllipsis"
  [void]$sp.Children.Add($thumb); [void]$sp.Children.Add($t); [void]$sp.Children.Add($h)
  $b.Content = $sp
  $id = $(if ($m) { $m.Id } else { "" })
  if ($id -eq [string]$script:s.MapId) { $b.Tag = "on" }
  $script:tiles[$b] = [pscustomobject]@{ Map = $m; Thumb = $thumb; Glyph = $glyph; HasImage = $false
                                         Search = $(if ($m) { "$($m.Title) $($m.Map)".ToLower() } else { "" }) }
  $b.Add_Click({ param($sender) Choose-Map $script:tiles[$sender].Map; Show-Screen "main" })
  Set-TileImage $script:tiles[$b] $false
  $b
}

function Set-TileImage($tile, [bool]$fade = $true) {
  if (-not $tile.Map -or $tile.HasImage) { return }
  $brush = Image-Brush $tile.Map.Preview
  if (-not $brush) { return }
  $tile.Thumb.Background = $brush; $tile.Glyph.Visibility = "Collapsed"; $tile.HasImage = $true
  if ($fade) { $tile.Thumb.BeginAnimation([Windows.UIElement]::OpacityProperty, (Anim 0 1 250)) }
}

function Pick-List { if ((El "TabWorkshop").IsChecked) { El "PickWorkshop" } else { El "PickOfficial" } }

function Fill-List($panel, $maps, [switch]$Menu) {
  $panel.Children.Clear()
  if ($Menu) { [void]$panel.Children.Add((New-Tile $null)) }
  foreach ($m in $maps) { [void]$panel.Children.Add((New-Tile $m)) }
}

function Open-Picker {
  $script:tiles = @{}
  $script:official = @(Official-Maps $script:s | Sort-Object Title)
  $script:workshop = @(Workshop-Maps $script:s | Sort-Object Title)
  Fill-List (El "PickOfficial") $script:official -Menu
  Fill-List (El "PickWorkshop") $script:workshop
  (El "TabOfficial").Content = "Официальные  $($script:official.Count)"
  (El "TabWorkshop").Content = "Мастерская  $($script:workshop.Count)"
  # open on the folder of the chosen map
  $script:loading = $true
  (El "TabWorkshop").IsChecked = $script:s.MapKind -eq "workshop"
  (El "TabOfficial").IsChecked = $script:s.MapKind -ne "workshop"
  $script:loading = $false
  (El "TbSearch").Text = ""
  Show-Tab
  Show-Screen "picker"
  Start-Previews
  (El "TbSearch").Focus() | Out-Null
}

function Show-Tab {
  $ws = [bool](El "TabWorkshop").IsChecked
  (El "PickWorkshop").Visibility = $(if ($ws) { "Visible" } else { "Collapsed" })
  (El "PickOfficial").Visibility = $(if ($ws) { "Collapsed" } else { "Visible" })
  (El "PickScroll").ScrollToTop()
  Filter-Picker
}

function Show-PickEmpty([string]$m) { $e = El "PickEmpty"; $e.Text = $m; $e.Visibility = $(if ($m) { "Visible" } else { "Collapsed" }) }

function Filter-Picker {
  $q = (El "TbSearch").Text.Trim().ToLower()
  (El "SearchHint").Visibility = $(if ($q) { "Collapsed" } else { "Visible" })
  $shown = 0
  foreach ($b in (Pick-List).Children) {
    $tile = $script:tiles[$b]
    $ok = -not $q -or ($tile.Map -and $tile.Search.Contains($q))
    $b.Visibility = $(if ($ok) { "Visible" } else { "Collapsed" })
    if ($ok -and $tile.Map) { $shown++ }
  }
  $ws = [bool](El "TabWorkshop").IsChecked
  if ($q -and -not $shown) { Show-PickEmpty "Ничего не найдено по «$q»" }
  elseif ($ws -and -not $script:workshop) { Show-PickEmpty "Нет подписанных карт. Подпишись на карту в мастерской Steam, и после загрузки она появится здесь" }
  else { Show-PickEmpty "" }
}

# previews come from a background process; the window picks them up as files appear
function Start-Previews {
  if ($script:prevProc -and -not $script:prevProc.HasExited) { return }
  $missing = @(@(Official-Maps $script:s) + @(Workshop-Items $script:s) | Where-Object { -not (Test-Path $_.Preview) })
  if ($missing) { $script:prevProc = Run-Hidden "previews"; $script:prevTimer.Start() }
}

# ---------------- mods ----------------
# Subscribed workshop items that are not maps (fakedemo.ps1 Workshop-Mods). The chosen ones are $s.Mods (ids);
# Play loads the map with all of them: map_workshop <map item>,<mod>,<mod> <map>.

function Mod-List { if ($null -eq $script:modList) { $script:modList = @(Workshop-Mods $script:s | Sort-Object Title) }; $script:modList }

function Chosen-Mods { $ids = @(Mod-Ids $script:s); if (-not $ids.Count) { return }; Mod-List | Where-Object { $ids -contains $_.Id } }

function Size-Text([long]$b) { if ($b -ge 1GB) { "{0:0.0} ГБ" -f ($b / 1GB) } else { "{0:0} МБ" -f [math]::Max(1, $b / 1MB) } }

function Update-ModsCard {
  $mods = @(Chosen-Mods)
  (El "ModsTitle").Text = $(if (-not $mods.Count) { "Моды" } elseif ($mods.Count -eq 1) { $mods[0].Title } else { "Модов: $($mods.Count)" })
  (El "ModsHint").Text = if (-not $mods.Count) { "без модов · оружие, модели, звуки из мастерской" }
                         elseif (-not $script:s.MapId) { "выбери карту: моды загружаются вместе с ней" }
                         elseif ($mods.Count -eq 1) { "$($mods[0].Parts -join ', ') · $(Size-Text $mods[0].Size)" }
                         else { ($mods | ForEach-Object Title) -join ', ' }
  (El "BtnModsClear").Visibility = $(if ($mods.Count) { "Visible" } else { "Collapsed" })
  $brush = if ($mods.Count) { Image-Brush $mods[0].Preview } else { $null }
  (El "ModsThumb").Background = $(if ($brush) { $brush } else { "#14FFFFFF" })
  (El "ModsGlyph").Visibility = $(if ($brush) { "Collapsed" } else { "Visible" })
}

function Set-ModChosen([string]$id, [bool]$on) {
  $ids = New-Object Collections.Generic.List[string]
  foreach ($x in Mod-Ids $script:s) { $ids.Add($x) }
  if ($on -and -not $ids.Contains($id)) { $ids.Add($id) } elseif (-not $on) { [void]$ids.Remove($id) }
  $script:s.Mods = $ids -join ","
  Save; Update-Summary
}

# one row: preview, title, what it changes and its size, a switch (the whole row toggles it)
function New-ModRow($m) {
  $card = New-Object Windows.Controls.Border
  $card.Style = $win.Resources["ClickCard"]; $card.Padding = "10"; $card.Margin = "0,0,0,8"
  $dock = New-Object Windows.Controls.DockPanel
  $sw = New-Object Windows.Controls.CheckBox
  $sw.Style = $win.Resources["Switch"]; $sw.VerticalAlignment = "Center"
  [Windows.Controls.DockPanel]::SetDock($sw, "Right")
  $sw.IsChecked = (Mod-Ids $script:s) -contains $m.Id
  $thumb = New-Object Windows.Controls.Border
  $thumb.Width = 80; $thumb.Height = 45; $thumb.CornerRadius = 8; $thumb.Background = "#14FFFFFF"; $thumb.Margin = "0,0,12,0"
  $glyph = New-Object Windows.Controls.TextBlock
  $glyph.Text = [string][char]0x2726; $glyph.FontSize = 18; $glyph.Foreground = "#60FFFFFF"
  $glyph.HorizontalAlignment = "Center"; $glyph.VerticalAlignment = "Center"
  $thumb.Child = $glyph
  $text = New-Object Windows.Controls.StackPanel
  $text.VerticalAlignment = "Center"
  $t = New-Object Windows.Controls.TextBlock
  $t.Text = $m.Title; $t.Style = $win.Resources["Label"]; $t.TextTrimming = "CharacterEllipsis"
  $h = New-Object Windows.Controls.TextBlock
  $h.Text = "$(if ($m.Parts) { $m.Parts -join ', ' } else { 'ресурсы' }) · $(Size-Text $m.Size)"
  $h.Style = $win.Resources["Hint"]; $h.TextTrimming = "CharacterEllipsis"
  [void]$text.Children.Add($t); [void]$text.Children.Add($h)
  [void]$dock.Children.Add($sw); [void]$dock.Children.Add($thumb); [void]$dock.Children.Add($text)
  $card.Child = $dock
  $card.ToolTip = "ID $($m.Id) · правый клик: открыть в мастерской"
  $row = [pscustomobject]@{ Map = $m; Thumb = $thumb; Glyph = $glyph; HasImage = $false; Switch = $sw
                            Search = "$($m.Title) $($m.Id) $($m.Parts -join ' ')".ToLower() }
  $script:modRows[$card] = $row
  $sw.Add_Click({ param($sender) $r = @($script:modRows.Values | Where-Object { $_.Switch -eq $sender })[0]; Set-ModChosen $r.Map.Id ([bool]$sender.IsChecked) })
  $card.Add_MouseLeftButtonUp({ param($sender, $e)
    if ($e.OriginalSource -is [Windows.Controls.Primitives.ToggleButton]) { return }
    $r = $script:modRows[$sender]; $r.Switch.IsChecked = -not $r.Switch.IsChecked; Set-ModChosen $r.Map.Id ([bool]$r.Switch.IsChecked) })
  $card.Add_MouseRightButtonUp({ param($sender) Start-Process "steam://openurl/https://steamcommunity.com/sharedfiles/filedetails/?id=$($script:modRows[$sender].Map.Id)" })
  Set-TileImage $row $false
  $card
}

function Open-Mods {
  $script:modList = $null   # read again: something may have been subscribed since
  $script:modRows = @{}
  $list = El "ModList"
  $list.Children.Clear()
  foreach ($m in Mod-List) { [void]$list.Children.Add((New-ModRow $m)) }
  (El "TbModSearch").Text = ""
  Filter-Mods
  Show-Screen "mods"
  Start-Previews
  (El "TbModSearch").Focus() | Out-Null
}

function Filter-Mods {
  $q = (El "TbModSearch").Text.Trim().ToLower()
  (El "ModSearchHint").Visibility = $(if ($q) { "Collapsed" } else { "Visible" })
  $shown = 0
  foreach ($c in (El "ModList").Children) {
    $ok = -not $q -or $script:modRows[$c].Search.Contains($q)
    $c.Visibility = $(if ($ok) { "Visible" } else { "Collapsed" })
    if ($ok) { $shown++ }
  }
  $e = El "ModEmpty"
  $e.Text = if (-not @(Mod-List).Count) { "Нет скачанных модов. Подпишись на мод в мастерской Steam: после загрузки он появится здесь" }
            elseif (-not $shown) { "Ничего не найдено по «$q»" } else { "" }
  $e.Visibility = $(if ($e.Text) { "Visible" } else { "Collapsed" })
}

# ---------------- takes ----------------
# The take logs FakeDirector writes (Documents\FakeDemo\takes\<map>\<folder>\takes.json), all of them,
# with the demos in game\csgo. Stars and notes are written back to the same files.

Add-Type -AssemblyName Microsoft.VisualBasic   # deleting to the Recycle Bin

function Find-TakeFile([string]$name) {
  if ($name -notmatch '^[\p{L}\p{Nd}_-]{1,120}$' -or $name -match '^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])$') { return "" }
  $csgo = try { Csgo $script:s } catch { return "" }
  foreach ($dir in $csgo, (Split-Path -Parent $csgo)) {
    $file = Join-Path $dir "$name.dem"
    if ([IO.File]::Exists($file)) { return $file }
  }
  Join-Path $csgo "$name.dem"
}

function Read-TakeLog([string]$json) {
  if (-not [IO.File]::Exists($json)) { throw "Demo journal no longer exists: $json" }
  try {
    $text = [IO.File]::ReadAllText($json)
    if (-not $text.TrimStart().StartsWith("[")) { throw "Expected an array" }
    $recs = @($text | ConvertFrom-Json -ErrorAction Stop | ForEach-Object { $_ })
    foreach ($r in $recs) {
      if ($null -eq $r -or $r.Demo -isnot [string] -or $r.Demo -notmatch '^[\p{L}\p{Nd}_-]{1,120}$' -or -not $r.Started) { throw "Invalid take entry" }
      foreach ($p in @{ Stars = 0; Note = "" }.GetEnumerator()) {
        if ($r.PSObject.Properties.Name -notcontains $p.Key) { $r | Add-Member $p.Key $p.Value }
      }
      if (-not $r.Stars) { $r.Stars = if ($r.Best) { 5 } else { switch ($r.Verdict) { "good" { 4 } "ok" { 3 } "bad" { 1 } default { 0 } } } }
    }
    $recs
  } catch { throw "Invalid demo journal: $json ($($_.Exception.Message))" }
}

function Load-Takes {
  $script:takeIssues = @()
  $root = Join-Path $Data "takes"
  if (-not (Test-Path $root)) { return @() }
  foreach ($j in Get-ChildItem $root -Recurse -Filter takes.json) {
    try { $recs = @(Read-TakeLog $j.FullName) }
    catch { $script:takeIssues += $_.Exception.Message; continue }
    foreach ($r in $recs) {
      $file = Find-TakeFile $r.Demo
      $info = if ($file) { [IO.FileInfo]::new($file) } else { $null }
      $exists = ($null -ne $info -and $info.Exists)
      [pscustomobject]@{
        Rec = $r; Map = $j.Directory.Parent.Name; Folder = $j.Directory.Name; Json = $j.FullName
        File = $file; Exists = $exists; Size = $(if ($exists) { $info.Length } else { 0 })
        When = $(try { [datetime]$r.Started } catch { Get-Date 0 })
      }
    }
  }
}

# The game uses the same mutex. Never serialize the visible WPF snapshot back to disk.
function Edit-TakeLog($t, [string]$action, $value) {
  $gate = [Threading.Mutex]::new($false, 'Local\FakeDemo.TakeStorage.v1')
  $held = $false
  $tmp = "$($t.Json).$([Guid]::NewGuid().ToString('N')).fdtmp"
  $backup = "$tmp.bak"
  $keepBackup = $false
  $moved = $false
  try {
    try { $held = $gate.WaitOne(2000) } catch [Threading.AbandonedMutexException] { $held = $true }
    if (-not $held) { throw "Demo journal is busy; try again." }
    $recs = @(Read-TakeLog $t.Json)
    $found = @($recs | Where-Object { $_.Demo -ieq $t.Rec.Demo -and [string]$_.Started -ceq [string]$t.Rec.Started })
    if ($found.Count -ne 1) { throw "Demo changed or is ambiguous; refresh the list." }
    $fresh = $found[0]
    $from = Find-TakeFile $fresh.Demo
    $hasFile = $from -and [IO.File]::Exists($from)
    $to = $null
    switch ($action) {
      Stars { $fresh.Stars = if ($fresh.Stars -eq $value) { 0 } else { $value } }
      Note { $fresh.Note = [string]$value }
      Rename {
        if (@($recs | Where-Object { $_.Demo -ieq $value }).Count -or [IO.File]::Exists((Find-TakeFile $value))) { throw "Demo '$value' already exists." }
        if ($hasFile) { $to = [IO.Path]::Combine([IO.Path]::GetDirectoryName($from), "$value.dem") }
        $fresh.Demo = $value
      }
      Delete { $recs = @($recs | Where-Object { -not [object]::ReferenceEquals($_, $fresh) }) }
      default { throw "Unknown demo journal action" }
    }
    foreach ($r in $recs) { foreach ($old in "Best", "Verdict") { $r.PSObject.Properties.Remove($old) } }
    $json = if ($recs.Count) { ConvertTo-Json -InputObject $recs -Depth 30 } else { "[]" }
    $stream = [IO.File]::Open($tmp, "CreateNew", "Write", "None")
    try {
      $bytes = [Text.Encoding]::UTF8.GetBytes($json)
      $stream.Write($bytes, 0, $bytes.Length)
      $stream.Flush($true)
    } finally { $stream.Dispose() }
    if ($to) { [IO.File]::Move($from, $to); $moved = $true }
    try {
      [IO.File]::Replace($tmp, $t.Json, $backup)
      if ($action -eq "Delete" -and $hasFile) { Move-TakeToRecycle $from }
    } catch {
      $failure = $_
      $errors = @()
      if ([IO.File]::Exists($backup)) {
        $keepBackup = $true
        try { [IO.File]::Replace($backup, $t.Json, [NullString]::Value); $keepBackup = $false }
        catch { $errors += "Journal backup: $backup ($($_.Exception.Message))" }
      }
      if ($moved) { try { [IO.File]::Move($to, $from) } catch { $errors += "Demo remains at $to ($($_.Exception.Message))" } }
      if ($errors.Count) { throw "Demo operation failed: $($failure.Exception.Message); $($errors -join '; ')" }
      throw $failure
    }
    $t.Rec = $fresh
    $t.File = if ($to) { $to } else { $from }
    $t.Exists = $action -ne "Delete" -and $hasFile
  } finally {
    try { [IO.File]::Delete($tmp) } catch { }
    if (-not $keepBackup) { try { [IO.File]::Delete($backup) } catch { } }
    if ($held) { $gate.ReleaseMutex() }
    $gate.Dispose()
  }
}

function Move-TakeToRecycle([string]$file) {
  [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteFile($file, "OnlyErrorDialogs", "SendToRecycleBin")
  if ([IO.File]::Exists($file)) { throw "Demo was not moved to the Recycle Bin: $file" }
}

function Size-Text([long]$b) { if ($b -lt 1MB) { "{0:0} КБ" -f ($b / 1KB) } elseif ($b -lt 1GB) { "{0:0.#} МБ" -f ($b / 1MB) } else { "{0:0.##} ГБ" -f ($b / 1GB) } }

function Takes-Word([int]$n) {
  $m = $n % 100; $k = $n % 10
  if ($m -ge 11 -and $m -le 14) { "демок" } elseif ($k -eq 1) { "демка" } elseif ($k -ge 2 -and $k -le 4) { "демки" } else { "демок" }
}

function Update-TakesCard {
  $t = @(try { Load-Takes } catch { })
  $best = $t | Sort-Object { $_.Rec.Stars }, When -Descending | Select-Object -First 1
  (El "TakesHint").Text = if ($script:takeIssues.Count) { $script:takeIssues[0] } elseif (-not $t) { "пока нет: H › Record demo в игре" }
    else { "$($t.Count) $(Takes-Word $t.Count) · $(Size-Text (($t | Measure-Object Size -Sum).Sum))$(if ($best.Rec.Stars) { " · лучший $('★' * $best.Rec.Stars) $($best.Rec.Demo)" })" }
}

function Open-Takes {
  $script:takes = @(Load-Takes)
  $script:loading = $true
  if (-not (El "TkStars").IsChecked) { (El "TkNew").IsChecked = $true }
  if (-not ((El "TkTop").IsChecked -or (El "TkNone").IsChecked -or (El "TkGone").IsChecked)) { (El "TkAll").IsChecked = $true }
  (El "TkSearch").Text = ""
  $script:loading = $false
  Fill-Takes
  Show-Screen "takes"
  if ($script:takeIssues.Count) { Show-Error ($script:takeIssues -join "; ") }
}

function Fill-Takes {
  $q = (El "TkSearch").Text.Trim().ToLower()
  (El "TkSearchHint").Visibility = $(if ($q) { "Collapsed" } else { "Visible" })
  $list = @($script:takes | Where-Object {
    $r = $_.Rec
    $ok = if ((El "TkTop").IsChecked) { $r.Stars -ge 4 } elseif ((El "TkNone").IsChecked) { -not $r.Stars } elseif ((El "TkGone").IsChecked) { -not $_.Exists } else { $true }
    $ok -and (-not $q -or ("$($r.Demo) $($_.Map) $($_.Folder) $($r.Note) $(($r.Bots | ForEach-Object { "$($_.Recording) $($_.BotName)" }) -join ' ')".ToLower().Contains($q)))
  })
  $list = if ((El "TkStars").IsChecked) { $list | Sort-Object @{ e = { $_.Rec.Stars }; Descending = $true }, @{ e = { $_.When }; Descending = $true } }
          else { $list | Sort-Object When -Descending }
  $panel = El "TkList"
  $panel.ItemsSource = @($list)
  [void]$panel.ApplyTemplate()
  $scroll = $panel.Template.FindName("TkScroll", $panel)
  if ($scroll) { $scroll.ScrollToTop() }
  $e = El "TkEmpty"
  $e.Text = if (-not $script:takes) { "Демок пока нет. В игре: H › Record demo, потом Stop demo или DEL — демка появится здесь." }
            elseif (-not $list) { "Ничего не найдено" } else { "" }
  $e.Visibility = $(if ($e.Text) { "Visible" } else { "Collapsed" })
  $all = @($script:takes)
  (El "TkTotal").Text = if ($all) { "$($all.Count) $(Takes-Word $all.Count) · $(Size-Text (($all | Measure-Object Size -Sum).Sum)) на диске" } else { "" }
}

function Tool-Button([string]$glyph, [string]$tip) {
  $b = New-Object Windows.Controls.Button
  $b.Style = $win.Resources["Tool"]; $b.Content = $glyph; $b.ToolTip = $tip
  $b.FontFamily = "Segoe MDL2 Assets"; $b.FontSize = 14; $b.Margin = "6,0,0,0"; $b.VerticalAlignment = "Top"
  $b
}

function Text-Line([string]$text, [string]$color, [double]$size) {
  $t = New-Object Windows.Controls.TextBlock
  $t.Text = $text; $t.Foreground = $color; $t.FontSize = $size; $t.TextTrimming = "CharacterEllipsis"; $t.Margin = "0,2,0,0"
  $t
}

# one take: stars and name, where and when, who played, a note; Watch / folder / delete on the right
function New-TakeItem($t) {
  $r = $t.Rec
  $card = New-Object Windows.Controls.Border
  $card.CornerRadius = 12; $card.Background = "#0DFFFFFF"; $card.Padding = "12,10"; $card.Margin = "0,0,0,8"
  $card.RenderTransform = New-Object Windows.Media.TranslateTransform
  if (-not $t.Exists) { $card.Opacity = 0.55 }
  $dock = New-Object Windows.Controls.DockPanel

  $tools = New-Object Windows.Controls.StackPanel; $tools.Orientation = "Horizontal"
  [Windows.Controls.DockPanel]::SetDock($tools, "Right")
  # handlers get the take from Tag: a GetNewClosure block would not see this script's functions
  $watch = Tool-Button ([string][char]0xE768) "Смотреть"; $watch.IsEnabled = $t.Exists
  $show = Tool-Button ([string][char]0xE838) "Показать в папке"; $show.IsEnabled = $t.Exists
  $del = Tool-Button ([string][char]0xE74D) "Удалить демку (в корзину)"
  foreach ($b in $watch, $show, $del) { $b.Tag = $t; [void]$tools.Children.Add($b) }
  $watch.Add_Click({ param($sender) try { Watch-Take $sender.Tag } catch { Show-Error $_.Exception.Message } })
  $show.Add_Click({ param($sender) Start-Process explorer.exe "/select,`"$($sender.Tag.File)`"" })
  $del.Add_Click({ param($sender) try { Delete-Take $sender.Tag } catch { Show-Error $_.Exception.Message } })
  [void]$dock.Children.Add($tools)

  $info = New-Object Windows.Controls.StackPanel
  $head = New-Object Windows.Controls.StackPanel; $head.Orientation = "Horizontal"
  # five stars: a click sets the rating, the lit last one again clears it
  for ($i = 1; $i -le 5; $i++) {
    $st = New-Object Windows.Controls.TextBlock
    $st.Text = [string][char]0x2605; $st.FontSize = 17; $st.Cursor = "Hand"; $st.Margin = "0,0,1,0"; $st.Tag = @{ N = $i; Take = $t }
    $st.Foreground = $(if ($i -le $r.Stars) { "#E4AE39" } else { "#30FFFFFF" })
    $st.Add_MouseLeftButtonDown({ param($sender, $e)
      $e.Handled = $true
      $tk = $sender.Tag.Take; $n = $sender.Tag.N
      try { Edit-TakeLog $tk Stars $n } catch { Show-Error $_.Exception.Message; return }
      foreach ($s2 in $sender.Parent.Children) { if ($s2.Tag -is [hashtable]) { $s2.Foreground = $(if ($s2.Tag.N -le $tk.Rec.Stars) { "#E4AE39" } else { "#30FFFFFF" }) } }
    })
    [void]$head.Children.Add($st)
  }
  $name = New-Object Windows.Controls.TextBlock
  $name.Text = $r.Demo; $name.Foreground = "White"; $name.FontSize = 14; $name.FontWeight = "SemiBold"; $name.Margin = "8,1,0,0"
  $name.TextTrimming = "CharacterEllipsis"; $name.Cursor = "IBeam"; $name.ToolTip = "Переименовать"
  # the name: click to rename, Enter or leaving the field renames the .dem too
  $nameEdit = New-Object Windows.Controls.TextBox
  $nameEdit.Style = $win.Resources["Field"]; $nameEdit.Visibility = "Collapsed"; $nameEdit.Margin = "8,0,0,0"; $nameEdit.MinWidth = 180
  $name.Tag = @{ Take = $t; Edit = $nameEdit }; $nameEdit.Tag = @{ Take = $t; Name = $name }
  $name.Add_MouseLeftButtonDown({ param($sender, $e)
    $e.Handled = $true
    $ed = $sender.Tag.Edit
    $ed.Text = $sender.Tag.Take.Rec.Demo; $sender.Visibility = "Collapsed"; $ed.Visibility = "Visible"; $ed.Focus() | Out-Null; $ed.SelectAll()
  })
  $nameEdit.Add_LostFocus({ param($sender)
    $nm = $sender.Tag.Name
    $sender.Visibility = "Collapsed"; $nm.Visibility = "Visible"
    try { Rename-Take $sender.Tag.Take $sender.Text.Trim(); $nm.Text = $sender.Tag.Take.Rec.Demo } catch { Show-Error $_.Exception.Message }
  })
  [void]$head.Children.Add($name); [void]$head.Children.Add($nameEdit)
  [void]$info.Children.Add($head)

  [void]$info.Children.Add((Text-Line "$($t.Map) / $($t.Folder) · $($t.When.ToString('dd.MM HH:mm'))" "#90FFFFFF" 12))
  $len = "$('{0:0.0}' -f [double]$r.Seconds) с · $(if ($t.Exists) { Size-Text $t.Size } else { 'файла демки нет' })"
  [void]$info.Children.Add((Text-Line $len $(if ($t.Exists) { "#90FFFFFF" } else { "#FF8170" }) 12))
  $bots = @($r.Bots | ForEach-Object { "$($_.Recording) → $($_.BotName) ($(if ($_.Team -eq 3) { 'CT' } else { 'T' }))" }) -join "  ·  "
  if ($bots) { [void]$info.Children.Add((Text-Line $bots "#70FFFFFF" 12)) }

  # the note: click to write, Enter or leaving the field saves
  $note = Text-Line $(if ($r.Note) { "«$($r.Note)»" } else { "+ заметка" }) $(if ($r.Note) { "#C8E8E8EC" } else { "#50FFFFFF" }) 12
  $note.FontStyle = $(if ($r.Note) { "Italic" } else { "Normal" }); $note.Cursor = "IBeam"; $note.Margin = "0,4,0,0"
  $edit = New-Object Windows.Controls.TextBox
  $edit.Style = $win.Resources["Field"]; $edit.Visibility = "Collapsed"; $edit.Margin = "0,4,0,0"; $edit.FontSize = 12
  $note.Tag = @{ Take = $t; Edit = $edit }; $edit.Tag = @{ Take = $t; Note = $note }
  $note.Add_MouseLeftButtonDown({ param($sender, $e)
    $e.Handled = $true
    $ed = $sender.Tag.Edit
    $ed.Text = $sender.Tag.Take.Rec.Note; $sender.Visibility = "Collapsed"; $ed.Visibility = "Visible"; $ed.Focus() | Out-Null; $ed.SelectAll()
  })
  $edit.Add_LostFocus({ param($sender)
    $tk = $sender.Tag.Take; $nt = $sender.Tag.Note
    try { Edit-TakeLog $tk Note $sender.Text.Trim() } catch { Show-Error $_.Exception.Message }
    $nt.Text = if ($tk.Rec.Note) { "«$($tk.Rec.Note)»" } else { "+ заметка" }
    $nt.Foreground = $(if ($tk.Rec.Note) { "#C8E8E8EC" } else { "#50FFFFFF" }); $nt.FontStyle = $(if ($tk.Rec.Note) { "Italic" } else { "Normal" })
    $sender.Visibility = "Collapsed"; $nt.Visibility = "Visible"
  })
  [void]$info.Children.Add($note); [void]$info.Children.Add($edit)

  [void]$dock.Children.Add($info)
  $card.Child = $dock
  $card
}

$takePresenter = [Windows.FrameworkElementFactory]::new([Windows.Controls.ContentControl])
# The placeholder needs the height of a plain card before Loaded builds its contents.
$takePresenter.SetValue([Windows.FrameworkElement]::MinHeightProperty, [double]104)
$takePresenter.AddHandler([Windows.FrameworkElement]::LoadedEvent, [Windows.RoutedEventHandler]{
  param($sender)
  if ($null -eq $sender.Content -and $sender.DataContext) { $sender.Content = New-TakeItem $sender.DataContext }
})
$takeTemplate = [Windows.DataTemplate]::new()
$takeTemplate.VisualTree = $takePresenter
(El "TkList").ItemTemplate = $takeTemplate

# the console port and password of the CS2 that runs now (from its command line), or $null
function Game-Netcon {
  $cl = (Get-CimInstance Win32_Process -Filter "Name='cs2.exe'" -ErrorAction SilentlyContinue | Select-Object -First 1).CommandLine
  if ($cl -notmatch '-netconport\s+(\d+)') { return $null }
  $port = [int]$Matches[1]
  $pass = if ($cl -match '-netconpassword\s+(\S+)') { $Matches[1] } else { "" }
  @{ Port = $port; Pass = $pass }
}

# CS2 running: the demo is typed into its console. Not running: Steam starts it with the demo, which is a
# normal start, so only with no plugins left in the game
function Watch-Take($t) {
  $t.File = Find-TakeFile $t.Rec.Demo
  if (-not $t.File -or -not [IO.File]::Exists($t.File)) { Show-Error "Демки $($t.Rec.Demo).dem уже нет в папке игры"; return }
  $demo = $t.Rec.Demo
  if (Cs2-Running) {
    $nc = Game-Netcon
    if (-not $nc) { Show-Error "CS2 запущена без консоли netcon: открой демку в игре (H › Demos › Watch) или закрой CS2"; return }
    $c = New-Object Net.Sockets.TcpClient
    try {
      $c.Connect("127.0.0.1", $nc.Port)
      $st = $c.GetStream()
      if ($nc.Pass) { Netcon-Send $st "PASS $($nc.Pass)" }
      Netcon-Send $st "exec fd_watch"   # through HLAE: exec v3 (fps_max) before the demo
      Netcon-Send $st "playdemo $demo"
      Start-Sleep -Milliseconds 300
    } finally { $c.Close() }
    Show-Info "Демка $demo запущена в CS2"
    return
  }
  if ((Status $script:s).PluginsOn) { Show-Error "Плагины остались в игре: сначала «Снять плагины», потом смотреть"; return }
  # through HLAE (setting): the demo opens with V3 and mirv_streams for the layers; HLAE only with -insecure.
  # The configs first: V3, its paths and fd_unfake (your binds after the demo) may not be in the game yet
  if ($script:s.Hlae) { Restore-OwnKeys $script:s; Install-Cfg $script:s }
  # through HLAE the console port stays on too (the other tools and the next Watch type into it); a plain start stays plain
  $nc = Netcon-Of $script:s
  $port = $(if ($script:s.Hlae -and $nc.Port) { @("-netconport", [string]$nc.Port) + $(if ($nc.Pass) { @("-netconpassword", $nc.Pass) } else { @() }) } else { @() })
  Start-Cs2 $script:s $(if ($script:s.Hlae) { @("-insecure") + $port + @("+exec", "fd_hlae", "+exec", "fd_watch", "+playdemo", $demo) } else { @("+playdemo", $demo) })
  Show-Info "Запускаю CS2 с демкой $demo$(if ($script:s.Hlae) { ' через HLAE' })…"
}

# names as in the game: latin letters, digits, _ and - (the demo is played by this name)
function Rename-Take($t, [string]$name) {
  $old = $t.Rec.Demo
  if (-not $name -or $name -eq $old) { return }
  if ($name -notmatch '^[A-Za-z0-9_-]{1,120}$' -or $name -match '^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$') { throw "Имя демки — только латиница, цифры, _ и -" }
  Edit-TakeLog $t Rename $name
  Show-Info "$old → $name"
}

function Delete-Take($t) {
  $what = if ($t.Exists) { "Удалить $($t.Rec.Demo).dem ($(Size-Text $t.Size)) в корзину и убрать из списка?" } else { "Убрать $($t.Rec.Demo) из списка? Файла уже нет." }
  if ([Windows.MessageBox]::Show($win, $what, "Удалить демку", "YesNo", "Question") -ne "Yes") { return }
  $hadFile = $t.Exists
  try { Edit-TakeLog $t Delete $null } catch { Show-Error $_.Exception.Message; return }
  $script:takes = @(Load-Takes)
  Fill-Takes
  Show-Info "$($t.Rec.Demo) удалён$(if ($hadFile) { ' в корзину' })"
}

# ---------------- keys ----------------

# a WPF key -> the name CS2 binds it by; $null = not a key for this
function Cs2-KeyName([string]$k) {
  if ($k -match '^[A-Z]$') { return $k.ToLower() }
  if ($k -match '^D(\d)$') { return $Matches[1] }
  if ($k -match '^F([1-9]|1[0-2])$') { return $k }
  $map = @{ Return = "ENTER"; Back = "BACKSPACE"; Delete = "DEL"; Insert = "INS"; Home = "HOME"; End = "END"; PageUp = "PGUP"; Prior = "PGUP"
    Next = "PGDN"; PageDown = "PGDN"; Tab = "TAB"; Space = "SPACE"; Left = "LEFTARROW"; Right = "RIGHTARROW"; Up = "UPARROW"; Down = "DOWNARROW"
    LeftShift = "SHIFT"; RightShift = "RSHIFT"; LeftCtrl = "CTRL"; RightCtrl = "RCTRL"; LeftAlt = "ALT"; RightAlt = "RALT"
    CapsLock = "CAPSLOCK"; Capital = "CAPSLOCK"; Pause = "PAUSE"; OemComma = ","; OemPeriod = "."; OemMinus = "-"; OemPlus = "="
    OemOpenBrackets = "["; Oem4 = "["; Oem6 = "]"; OemCloseBrackets = "]"; Oem1 = "SEMICOLON"; OemSemicolon = "SEMICOLON"
    Oem7 = "'"; OemQuotes = "'"; Oem2 = "/"; OemQuestion = "/"; Oem5 = "\"; OemPipe = "\" }
  $map[$k]
}

function Key-Label([string]$k) {
  if (-not $k) { return "—" }
  if ($k -match '^MOUSE(\d)$') { return "Мышь $($Matches[1])" }
  if ($k.Length -eq 1) { return $k.ToUpper() }
  $k
}

# the player's own binds (the clean copy the launcher keeps), to show what a key does in a normal game
function Own-Binds {
  $own = @{}
  try {
    $acc = Pick-Account $script:s
    $snap = Join-Path $Data "backup\keys_$($acc.Id).vcfg"
    $src = if (Test-Path $snap) { $snap } else { $acc.Keys }
    foreach ($l in Get-Content $src) {
      $m = [regex]::Match($l, '^\s*"([^"]+)"\s+"([^"]*)"\s*$')
      if ($m.Success -and $m.Groups[2].Value -and $m.Groups[2].Value -ne "<unbound>" -and $m.Groups[2].Value -notmatch '(fd_|fm_|fw_)') { $own[$m.Groups[1].Value.ToUpper()] = $m.Groups[2].Value }
    }
  } catch { }
  $own
}

function Update-KeysCard {
  $b = @(Key-Binds)
  $changed = @($b | Where-Object { $x = $_; $x.Key -ne ($KeyActions | Where-Object { $_.Cmd -eq $x.Cmd }).Key }).Count
  (El "KeysHint").Text = "$($b.Count) действий: меню, запись, боты, Wallhack…$(if ($changed) { " · изменено: $changed" })"
  Update-CfgCard; Update-HlaeCfgCard
}

# your own configs (fakedemo.ps1 Install-UserCfgs copies them into the game on Play)
function Update-CfgCard {
  $all = @(Get-ChildItem $UserCfgDir -File -Filter *.cfg -ErrorAction SilentlyContinue).Count
  $auto = @(Get-ChildItem (Join-Path $UserCfgDir "auto") -File -Filter *.cfg -ErrorAction SilentlyContinue).Count
  (El "CfgHint").Text = $(if ($all + $auto) { "в меню H › Configs: $($all + $auto)" + $(if ($auto) { ", сами при входе в fake: $auto (папка auto)" } else { "" }) }
    else { "пока нет. Открыть папку: .cfg сюда — запуск из меню H › Configs, в папку auto — сами при входе в fake" })
}

function Open-UserCfgs { Ensure-UserCfgDir; Start-Process explorer.exe $UserCfgDir }

function Update-HlaeCfgCard {
  $all = @(Get-ChildItem $HlaeCfgDir -File -Filter *.cfg -ErrorAction SilentlyContinue).Count
  $auto = @(Get-ChildItem (Join-Path $HlaeCfgDir "auto") -File -Filter *.cfg -ErrorAction SilentlyContinue).Count
  $js = @(Get-ChildItem $HlaeCfgDir -File -Filter *.js -ErrorAction SilentlyContinue).Count
  (El "HlaeCfgHint").Text = $(if ($all + $auto + $js) {
      "в демке: exec fdh/<имя> — $all, сами после V3 — $auto (папка auto)" + $(if ($js) { " · скриптов .js: $js — это код внутри игры, только от тех, кому доверяешь" } else { "" }) }
    else { "пока нет. Открыть папку: .cfg, .js, .xml для демок через HLAE; в папку auto — сами в каждой демке" })
}

function Open-HlaeCfgs { Ensure-HlaeCfgDir; Start-Process explorer.exe $HlaeCfgDir }

function Open-Keys {
  $script:binds = @(Key-Binds)
  $script:own = Own-Binds
  $script:capture = $null
  (El "KyMsg").Text = ""
  Fill-Keys
  (El "KyScroll").ScrollToTop()
  Show-Screen "binds"
}

function Fill-Keys {
  $panel = El "KyList"; $panel.Children.Clear()
  $group = ""
  foreach ($b in $script:binds) {
    if ($b.Group -ne $group) {
      $group = $b.Group
      $cap = New-Object Windows.Controls.TextBlock
      $cap.Style = $win.Resources["Caption"]; $cap.Text = $group
      if ($panel.Children.Count -eq 0) { $cap.Margin = "2,0,0,6" }
      [void]$panel.Children.Add($cap)
    }
    $def = ($KeyActions | Where-Object { $_.Cmd -eq $b.Cmd }).Key
    $row = New-Object Windows.Controls.DockPanel; $row.Margin = "0,0,0,6"
    $key = New-Object Windows.Controls.Button
    $key.Style = $win.Resources["Small"]; $key.Content = Key-Label $b.Key; $key.MinWidth = 96; $key.Tag = $b
    $key.ToolTip = "Нажми и потом клавишу; правая кнопка — без клавиши"
    if ($b.Key -ne $def) { $key.Foreground = $gold }
    $key.Add_Click({ param($sender) Start-KeyCapture $sender })
    $key.Add_MouseRightButtonUp({ param($sender, $e) $e.Handled = $true; Set-Key $sender.Tag "" })
    [Windows.Controls.DockPanel]::SetDock($key, "Right")
    $reset = Tool-Button ([string][char]0xE72C) "Вернуть $(Key-Label $def)"
    $reset.Tag = $b; $reset.Margin = "0,0,6,0"; $reset.VerticalAlignment = "Center"
    $reset.Visibility = $(if ($b.Key -ne $def) { "Visible" } else { "Hidden" })
    $reset.Add_Click({ param($sender) $x = $sender.Tag; Set-Key $x ($KeyActions | Where-Object { $_.Cmd -eq $x.Cmd }).Key })
    [Windows.Controls.DockPanel]::SetDock($reset, "Right")
    [void]$row.Children.Add($key); [void]$row.Children.Add($reset)
    $text = New-Object Windows.Controls.StackPanel; $text.VerticalAlignment = "Center"
    $t1 = New-Object Windows.Controls.TextBlock
    $t1.Text = $b.Text; $t1.Foreground = "White"; $t1.FontSize = 14; $t1.TextTrimming = "CharacterEllipsis"
    [void]$text.Children.Add($t1)
    $own = if ($b.Key) { $script:own[$b.Key.ToUpper()] }
    if ($own) { [void]$text.Children.Add((Text-Line "в обычной игре: $own" "#60FFFFFF" 11)) }
    [void]$row.Children.Add($text)
    [void]$panel.Children.Add($row)
  }
}

function Start-KeyCapture($button) {
  if ($script:capture) { $script:capture.Content = Key-Label $script:capture.Tag.Key }
  $script:capture = $button
  $button.Content = "нажми…"
  (El "KyMsg").Text = "Нажми клавишу или кнопку мыши (средняя, боковые). Esc — отмена."
}

function Set-Key($b, [string]$key) {
  $script:capture = $null
  if ($key -match '^[1-9]$') { (El "KyMsg").Text = "1–9 выбирают пункты меню H: возьми другую клавишу"; Fill-Keys; return }
  if (($b.Cmd -eq "fm_menu" -and -not $key) -or
      ($b.Cmd -ne "fm_menu" -and $key -and @($script:binds | Where-Object { $_.Cmd -eq "fm_menu" -and $_.Key -eq $key }).Count)) {
    (El "KyMsg").Text = "Сначала назначь другую клавишу для меню FakeDemo"
    Fill-Keys
    return
  }
  $msg = if ($key) { "$($b.Text): $(Key-Label $key)" } else { "$($b.Text): без клавиши" }
  foreach ($o in $script:binds | Where-Object { $key -and $_.Key -eq $key -and $_.Cmd -ne $b.Cmd }) {
    $o.Key = ""
    $msg += ". Снята с «$($o.Text)»"
  }
  $b.Key = $key
  try { Save-KeyBinds $script:binds $b }
  catch { $msg = "Не удалось сохранить клавиши: $($_.Exception.Message)" }
  $script:binds = @(Key-Binds)
  (El "KyMsg").Text = $msg
  $off = (El "KyScroll").VerticalOffset
  Fill-Keys
  (El "KyScroll").ScrollToVerticalOffset($off)
}

# ---------------- actions ----------------

function Show-Line([string]$m, [string]$color) {
  foreach ($l in (El "LogText"), (El "TkMsg")) {   # the takes screen has its own line
    $l.Text = $m; $l.Foreground = $color
    $l.Visibility = $(if ($m) { "Visible" } else { "Collapsed" })
  }
}
function Show-Error([string]$m) { Show-Line $m "#FF8170" }
function Show-Info([string]$m) { Show-Line $m "#80FFFFFF" }

# Report worker lives in a separate in-process runspace; no UI or environment mutation there.
function New-ReportArchiveWorker([string]$entry, $settings) {
  $snapshot = @{}
  foreach ($p in $settings.PSObject.Properties) { $snapshot[$p.Name] = $p.Value }
  $rs = [System.Management.Automation.Runspaces.RunspaceFactory]::CreateRunspace()
  try {
    $rs.ApartmentState = 'MTA'
    $rs.ThreadOptions = 'ReuseThread'
    $rs.OpenAsync()
    @{ Runspace = $rs; Entry = $entry; Settings = [pscustomobject]$snapshot; Pipe = $null; Pending = $null }
  } catch {
    $rs.Dispose()
    throw
  }
}

function Start-ReportArchivePipeline($worker) {
  $worker.Pipe = [PowerShell]::Create()
  $worker.Pipe.Runspace = $worker.Runspace
  [void]$worker.Pipe.AddScript({
    param($entry, $settings)
    $ErrorActionPreference = 'Stop'
    . $entry
    Make-Report $settings
  }).AddArgument($worker.Entry).AddArgument($worker.Settings)
  $worker.Pending = $worker.Pipe.BeginInvoke()
}

function Receive-ReportArchive($worker, [switch]$Wait) {
  if (-not $worker.Pending) {
    if ($Wait) {
      while ($worker.Runspace.RunspaceStateInfo.State -eq 'Opening') {
        [Threading.Thread]::Sleep(15)
      }
    }
    $state = $worker.Runspace.RunspaceStateInfo
    if ($state.State -eq 'Opening') { return }
    if ($state.State -ne 'Opened') {
      if ($state.Reason) { throw $state.Reason }
      throw "Report runspace did not open: $($state.State)"
    }
    Start-ReportArchivePipeline $worker
  }
  if (-not $Wait -and -not $worker.Pending.IsCompleted) { return }
  $out = @($worker.Pipe.EndInvoke($worker.Pending))
  if ($worker.Pipe.Streams.Error.Count) { throw $worker.Pipe.Streams.Error[0] }
  if ($out.Count -ne 1 -or -not (Test-Path -LiteralPath ([string]$out[0]) -PathType Leaf)) {
    throw "Сбор отчёта прерван"
  }
  [string]$out[0]
}

function Close-ReportArchiveWorker($worker) {
  try { if ($worker.Pipe) { $worker.Pipe.Dispose() } }
  finally { if ($worker.Runspace) { $worker.Runspace.Dispose() } }
}

function Complete-ReportArchive {
  $worker = $script:reportArchive
  if (-not $worker) { return }
  $finished = $true
  try {
    $zip = Receive-ReportArchive $worker
    if (-not $zip) { $finished = $false; return }
  } catch {
    Show-Error "Отчёт не собран: $($_.Exception.Message)"
    (El "BtnReport").IsEnabled = $true
    return
  } finally {
    if ($finished) {
      $script:reportTimer.Stop()
      $script:reportArchive = $null
      Close-ReportArchiveWorker $worker
    }
  }
  try {
    if ($script:reportEndpoint) {
      $prompt = "Полный архив сохранён на рабочем столе.`n`nОтправить в папку разработчика на Google Диске версии программы и последние события лаунчера? Дампы, настройки и полные журналы останутся в локальном архиве."
      if ([Windows.MessageBox]::Show($win, $prompt, "Отправить диагностику", "YesNo", "Question", "No") -eq "Yes") {
        $script:reportUpload = Start-ReportUpload $script:reportEndpoint (New-ReportSummary $script:s)
        Show-Info "Отправляю диагностику…"
        return
      }
    }
    Show-Info "Отчёт сохранён на рабочем столе."
    Start-Process explorer.exe "/select,`"$zip`""
  } catch { Show-Error "Архив сохранён на рабочем столе. $($_.Exception.Message)" }
  finally { (El "BtnReport").IsEnabled = -not $script:reportUpload }
}

function Complete-ReportUpload {
  $upload = $script:reportUpload
  if (-not $upload -or -not $upload.Task.IsCompleted) { return }
  try {
    $id = Read-ReportReceipt $upload
    Show-Info "Диагностика принята. Номер отчёта $id."
  } catch {
    Show-Error "Не удалось подтвердить отправку. Архив сохранён на рабочем столе."
  } finally {
    $script:reportUpload = $null
    (El "BtnReport").IsEnabled = $true
  }
}

# after an update: the new launcher, as the exe when there is one
function Start-Launcher {
  $exe = Join-Path $here "FakeDemo.exe"
  if (Test-Path $exe) { Start-Process $exe }
  else { Start-Process cmd.exe -WindowStyle Hidden -ArgumentList "/c", "`"$(Join-Path $here 'FakeDemo.cmd')`"" }
}

function Playing { $script:proc -and -not $script:proc.HasExited }

function Run-Hidden([string]$cmd) {
  Start-Process powershell.exe -WindowStyle Hidden -PassThru -ArgumentList @(
    "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", "`"$(Join-Path $here 'fakedemo.ps1')`"", $cmd)
}

function Start-Play {
  if (Playing -or -not (El "BtnPlay").IsEnabled) { return }
  [Windows.Input.Keyboard]::ClearFocus()   # a field being edited saves on lost focus
  Save-Settings $script:s
  if (Test-Path $LogFile) { try { Remove-Item $LogFile } catch { try { [IO.File]::WriteAllText($LogFile, "") } catch { } } }
  $script:proc = Run-Hidden "play"
  $script:minimizeAfterLaunchUntil = [DateTime]::UtcNow.AddSeconds(90)
  Refresh
}

function Do-Update {
  if ($script:updProc -or ($script:checkProc -and -not $script:checkProc.HasExited)) { return }
  if (Playing -or (Cs2-Running)) { Show-Error "Сначала закрой CS2"; return }
  if (-not $script:update) { $script:checkAsked = $true; Start-Check -Force; Show-Info "Проверяю…"; return }
  $button = El "BtnUpdate"
  $button.IsEnabled = $false
  (El "BtnPlay").IsEnabled = $false
  try { $script:updProc = Run-Hidden "update"; $button.Content = "Обновляю до $($script:update.Version)…" }
  catch { $button.IsEnabled = $true; Refresh; Show-Error $_.Exception.Message }
}

# the GitHub check runs as its own process so the window opens at once
function Start-Check([switch]$Force) {
  $f = Join-Path $Data "latest.json"
  if (-not $Force -and (Test-Path $f) -and ((Get-Date) - (Get-Item $f).LastWriteTime).TotalHours -lt 6) { return }
  if (Test-Path $f) { Remove-Item $f }
  $script:checkProc = Run-Hidden "check"
}

function Read-Check {
  if ($script:checkProc -and -not $script:checkProc.HasExited) { return }
  $f = Join-Path $Data "latest.json"
  if (-not (Test-Path $f)) {
    if ($script:checkProc) {
      $script:checkProc = $null
      if ($script:checkAsked) {
        $why = try { (Get-Content (Join-Path $Data "latest_error.txt") -Raw -Encoding UTF8).Trim() } catch { "" }
        Show-Error "Не удалось проверить обновления: $(if ($why) { $why } else { 'нет связи с GitHub' })"; $script:checkAsked = $false
      }
    }
    return
  }
  if (-not $script:checkProc -and -not $script:checkAsked -and $script:update) { return }   # already shown
  $script:checkProc = $null
  $r = Get-Content $f -Raw -Encoding UTF8 | ConvertFrom-Json
  if ($r.Version -and [version]$r.Version -gt [version]$Version) {
    $script:update = $r
    $b = El "BtnUpdate"; $b.Content = "Обновить до $($r.Version)"; $b.Foreground = $gold
  } elseif ($script:checkAsked) { Show-Info "У тебя последняя версия $Version" }
  $script:checkAsked = $false
}

# status: plugins / CS2 / session, refreshed every second
function Refresh {
  $dot = El "Dot"; $txt = El "StatusText"; $play = El "BtnPlay"; $off = El "BtnOff"
  try { $st = Status $script:s } catch {
    $dot.Fill = "#FF6A55"; $txt.Text = "Статус CS2 недоступен: $($_.Exception.Message)"
    $off.Visibility = "Collapsed"
    $play.IsEnabled = $false; return
  }
  $playing = Playing
  if ($script:minimizeAfterLaunchUntil) {
    if ([DateTime]::UtcNow -gt $script:minimizeAfterLaunchUntil -or
        ($script:proc -and $script:proc.HasExited -and $script:proc.ExitCode -ne 0)) {
      $script:minimizeAfterLaunchUntil = $null
    } elseif ($st.Cs2Running) {
      # Consume once so a user who restores the launcher can keep it open.
      $script:minimizeAfterLaunchUntil = $null
      $win.WindowState = "Minimized"
    }
  }
  $play.IsEnabled = -not $script:updProc -and -not $playing -and -not $st.Cs2Running -and -not $st.CleanupWarning
  (El "PlayText").Text = if ($playing) { "Идёт сессия" } elseif ($st.Cs2Running) { "CS2 уже запущена" } else { "Играть" }
  $off.Visibility = $(if ($st.CleanupAvailable -and -not $playing -and -not $st.Cs2Running) { "Visible" } else { "Collapsed" })
  $card = El "StatusCard"
  $card.Background = $(if ($st.PluginsOn -and -not $playing) { "#22FF6A55" } else { "#0DFFFFFF" })
  if ($playing) {
    $dot.Fill = $gold
    $txt.Text = if ($st.Cs2Running) { "Плагины снимутся сами, когда ты закроешь CS2" } else { "Готовлю и запускаю CS2…" }
  } elseif ($st.CleanupWarning) {
    $dot.Fill = "#FF6A55"
    $txt.Text = "Проверь установку: $($st.CleanupWarning)"
  } elseif ($st.PluginsOn) {
    $dot.Fill = "#FF6A55"
    $txt.Text = if ($st.Cs2Running) { "Плагины в игре. Только -insecure, без матчмейкинга" } else { "Плагины остались в игре. Не запускай CS2 из Steam" }
  } elseif ($st.Cs2Running) {
    $dot.Fill = "#5BD08A"; $txt.Text = "CS2 запущена без плагинов"
  } else {
    $dot.Fill = "#5BD08A"; $txt.Text = "Готово к запуску. Плагинов в игре нет"
  }
  if ($script:proc -and $script:proc.HasExited -and -not $script:procSeen) {
    $script:procSeen = $true
    $log = Log-Lines
    $last = if ($log.Count) { $log[-1] } else { "" }
    # an error message may run over several lines: the ERROR line is the one to show
    if ($script:proc.ExitCode -ne 0) { $err = @($log | Where-Object { $_ -match '^\S+ ERROR: ' }); Show-Error $(if ($err.Count) { $err[-1] } else { $last }) }
    else { Show-Info $last }
  } elseif ($playing) {
    $script:procSeen = $false
    $log = Log-Lines; if ($log.Count) { Show-Info $log[-1] }   # a read that failed keeps the line shown
  }
  if ($script:updProc -and $script:updProc.HasExited) {
    if ($script:updProc.ExitCode -eq 0) {
      Start-Launcher
      $win.Close()
    } else {
      $log = Log-Lines
      Show-Error $(if ($log.Count) { $log[-1] } else { "Обновление не удалось" })
      $script:updProc = $null
      (El "BtnUpdate").IsEnabled = $true
      (El "BtnUpdate").Content = "Повторить обновление"
    }
  }
  Read-Check
}

# ---------------- events ----------------

# the window moves by any empty spot of the panel, edges included (buttons, switches and fields
# handle their own clicks, so this only gets what nobody took); DragMove throws if the button is already up
(El "Panel").Add_MouseLeftButtonDown({ try { $win.DragMove() } catch { } })
(El "BtnClose").Add_Click({ $win.Close() })
(El "BtnMinimize").Add_Click({ $win.WindowState = "Minimized" })
(El "BtnGear").Add_Click({ Show-Screen $(if ((Screen) -eq "settings") { "main" } else { "settings" }) })
(El "BtnPickBack").Add_Click({ Show-Screen "main" })
(El "BtnWorkshop").Add_Click({ Start-Process "steam://openurl/https://steamcommunity.com/app/730/workshop/" })
(El "BtnModWorkshop").Add_Click({ Start-Process "steam://openurl/https://steamcommunity.com/app/730/workshop/" })
(El "ModsCard").Add_MouseLeftButtonDown({ param($sender, $e) $e.Handled = $true; try { Open-Mods } catch { Show-Error $_.Exception.Message } })
(El "BtnModsClear").Add_Click({ param($sender, $e) $e.Handled = $true; $script:s.Mods = ""; Save; Update-Summary })
(El "BtnModsBack").Add_Click({ Show-Screen "main" })
(El "TbModSearch").Add_TextChanged({ Filter-Mods })
(El "TbSearch").Add_TextChanged({ Filter-Picker })
(El "TabOfficial").Add_Checked({ if (-not $script:loading) { Show-Tab; Animate-In (Pick-List) 25 8 } })
(El "TabWorkshop").Add_Checked({ if (-not $script:loading) { Show-Tab; Animate-In (Pick-List) 25 8 } })
(El "BtnMapClear").Add_Click({ Choose-Map $null })
# on mouse down, and marked handled: otherwise the panel starts moving the window and eats the click
(El "MapCard").Add_MouseLeftButtonDown({ param($sender, $e) $e.Handled = $true; try { Open-Picker } catch { Show-Error $_.Exception.Message } })
(El "BtnBack").Add_Click({ Show-Screen "main" })
(El "TakesCard").Add_MouseLeftButtonDown({ param($sender, $e) $e.Handled = $true; try { Open-Takes } catch { Show-Error $_.Exception.Message } })
(El "BtnTkBack").Add_Click({ Show-Screen "main" })
(El "CfgCard").Add_MouseLeftButtonDown({ param($sender, $e) $e.Handled = $true; try { Open-UserCfgs } catch { Show-Error $_.Exception.Message } })
(El "HlaeCfgCard").Add_MouseLeftButtonDown({ param($sender, $e) $e.Handled = $true; try { Open-HlaeCfgs } catch { Show-Error $_.Exception.Message } })
(El "KeysCard").Add_MouseLeftButtonDown({ param($sender, $e) $e.Handled = $true; try { Open-Keys } catch { Show-Error $_.Exception.Message } })
(El "BtnKyBack").Add_Click({ $script:capture = $null; Show-Screen "settings" })
(El "BtnKyReset").Add_Click({
  if ([Windows.MessageBox]::Show($win, "Вернуть все клавиши fake-режима по умолчанию?", "Клавиши", "YesNo", "Question") -ne "Yes") { return }
  try { Save-KeyBinds $KeyActions } catch { (El "KyMsg").Text = $_.Exception.Message; return }
  $script:binds = @(Key-Binds); $script:capture = $null
  Fill-Keys
  (El "KyMsg").Text = "Все клавиши по умолчанию"
})
# the middle and side mouse buttons can be keys too
$win.Add_PreviewMouseDown({ param($sender, $e)
  if (-not $script:capture) { return }
  $m = switch ("$($e.ChangedButton)") { "Middle" { "MOUSE3" } "XButton1" { "MOUSE4" } "XButton2" { "MOUSE5" } default { $null } }
  if ($m) { $e.Handled = $true; Set-Key $script:capture.Tag $m }
})
(El "TkSearch").Add_TextChanged({ if (-not $script:loading) { Fill-Takes } })
foreach ($n in "TkNew", "TkStars", "TkAll", "TkTop", "TkNone", "TkGone") {
  (El $n).Add_Checked({ if (-not $script:loading) { Fill-Takes } })
}
(El "BtnPlay").Add_Click({ try { Start-Play } catch { Show-Error $_.Exception.Message } })
(El "BtnOff").Add_Click({ try { Plugins-Off $script:s; Show-Info "Плагины сняты, CS2 чиста"; Refresh } catch { Show-Error $_.Exception.Message } })
(El "BtnFolder").Add_Click({ New-Item -ItemType Directory -Force $Data | Out-Null; Start-Process explorer.exe $Data })
(El "BtnUpdate").Add_Click({ try { Do-Update } catch { Show-Error $_.Exception.Message } })
(El "BtnReport").Add_Click({
  if ($script:reportArchive -or $script:reportUpload) { return }
  try {
    $script:reportArchive = New-ReportArchiveWorker (Join-Path $here "fakedemo.ps1") $script:s
    $script:reportTimer.Start()
    (El "BtnReport").IsEnabled = $false
    Show-Info "Собираю отчёт…"
  } catch { Show-Error "Отчёт не собран: $($_.Exception.Message)" }
})
(El "BtnBinds").Add_Click({
  try { Install-Cfg $script:s; Show-Screen "main"; Show-Info "Конфиги и fd_unfake.cfg обновлены из твоих биндов" } catch { Show-Error $_.Exception.Message } })
(El "BtnShortcut").Add_Click({
  try {
    $lnk = Join-Path ([Environment]::GetFolderPath("Desktop")) "FakeDemo.lnk"
    $sc = (New-Object -ComObject WScript.Shell).CreateShortcut($lnk)
    $exe = Join-Path $here "FakeDemo.exe"
    if (Test-Path $exe) { $sc.TargetPath = $exe; $sc.IconLocation = "$exe,0" } else { $sc.TargetPath = Join-Path $here "FakeDemo.cmd" }
    $sc.WorkingDirectory = $here; $sc.Description = "FakeDemo for CS2"; $sc.Save()
    Show-Screen "main"; Show-Info "Ярлык FakeDemo на рабочем столе"
  } catch { Show-Error $_.Exception.Message } })
# the Explorer-style folder dialog (IFileDialog with FOS_PICKFOLDERS) instead of the old tree of FolderBrowserDialog
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class FolderPicker {
  [ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")] class FileOpenDialog { }
  [ComImport, Guid("42F85136-DB7E-439C-85F1-E4075D135FC8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IFileDialog {
    [PreserveSig] int Show(IntPtr owner);
    void SetFileTypes(); void SetFileTypeIndex(); void GetFileTypeIndex(); void Advise(); void Unadvise();
    void SetOptions(uint fos); void GetOptions(out uint fos);
    void SetDefaultFolder(IShellItem si); void SetFolder(IShellItem si);
    void GetFolder(); void GetCurrentSelection();
    void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name); void GetFileName();
    void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
    void SetOkButtonLabel(); void SetFileNameLabel();
    void GetResult(out IShellItem si);
  }
  [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IShellItem {
    void BindToHandler(); void GetParent();
    void GetDisplayName(uint sigdn, [MarshalAs(UnmanagedType.LPWStr)] out string name);
  }
  [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
  static extern void SHCreateItemFromParsingName(string path, IntPtr bc, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IShellItem si);

  public static string Pick(IntPtr owner, string title, string start) {
    var d = (IFileDialog)new FileOpenDialog();
    d.SetOptions(0x20 | 0x40 | 0x800);   // pick folders, file system only, path must exist
    d.SetTitle(title);
    if (!string.IsNullOrEmpty(start) && System.IO.Directory.Exists(start)) {
      try { IShellItem si; SHCreateItemFromParsingName(start, IntPtr.Zero, typeof(IShellItem).GUID, out si); d.SetFolder(si); } catch { }
    }
    if (d.Show(owner) != 0) return null;
    IShellItem r; d.GetResult(out r);
    string path; r.GetDisplayName(0x80058000, out path);   // SIGDN_FILESYSPATH
    return path;
  }
}
'@
(El "BtnBrowse").Add_Click({
  $owner = (New-Object Windows.Interop.WindowInteropHelper $win).Handle
  $path = [FolderPicker]::Pick($owner, "Папка Counter-Strike Global Offensive", $script:s.Cs2Path)
  if (-not $path) { return }
  if (-not (Test-Path ([IO.Path]::Combine($path, "game\csgo\gameinfo.gi")))) { Show-Error "Это не папка CS2: нет game\csgo\gameinfo.gi"; return }
  $script:s.Cs2Path = $path; (El "TbCs2").Text = $path; Save; Refresh
})

(El "BtnHlaeDir").Add_Click({
  $owner = (New-Object Windows.Interop.WindowInteropHelper $win).Handle
  $h = Find-Hlae $script:s
  $path = [FolderPicker]::Pick($owner, "Папка HLAE (где лежит HLAE.exe)", $(if ($h) { Split-Path $h } else { $env:ProgramFiles }))
  if (-not $path) { return }
  $exe = Hlae-Exe $path
  if (-not $exe) { Show-Error "Это не папка HLAE: нужны HLAE.exe и x64\AfxHookSource2.dll"; return }
  $script:s.HlaePath = $exe; Save; Update-HlaeHint
})

(El "BtnRecDir").Add_Click({
  $owner = (New-Object Windows.Interop.WindowInteropHelper $win).Handle
  $path = [FolderPicker]::Pick($owner, "Папка для записи HLAE", (Hlae-RecDir $script:s))
  if (-not $path) { return }
  # the cfg line is plain text in the game's console: keep to paths that surely survive it
  if ($path -notmatch '^[\x20-\x7E]+$' -or $path -match '"') { Show-Error "Только латиница в пути: путь с русскими буквами CS2 может не прочитать"; return }
  $script:s.HlaeRecDir = $path; (El "TbRecDir").Text = $path; Save
})

(El "SwPlugins").Add_Click({ $script:s.Plugins = [bool](El "SwPlugins").IsChecked; Save; Update-Summary })
(El "SwDirector").Add_Click({ $script:s.FakeDirector = [bool](El "SwDirector").IsChecked; Save })
(El "SwWallhack").Add_Click({ $script:s.FakeWallhack = [bool](El "SwWallhack").IsChecked; Save })
(El "SwExecFd").Add_Click({ $script:s.ExecFd = [bool](El "SwExecFd").IsChecked; Save; Update-Summary })
(El "SwHlae").Add_Click({ $script:s.Hlae = [bool](El "SwHlae").IsChecked; Save; Update-Summary; Update-HlaeHint })
# settings in three pages instead of one long column
foreach ($t in "SetGame", "SetFake", "SetHlae") {
  (El $t).Add_Checked({ param($sender, $e)
    $page = $sender.Name -replace '^Set', 'Page'
    foreach ($x in "PageGame", "PageFake", "PageHlae") { (El $x).Visibility = $(if ($x -eq $page) { "Visible" } else { "Collapsed" }) } })
}
(El "SetGame").IsChecked = $true
# fields save on every change: going Back or pressing Play while still typing kept no lost focus,
# and the value was gone
(El "TbOptions").Add_TextChanged({ $script:s.LaunchOptions = (El "TbOptions").Text.Trim(); Save })
(El "TbPass").Add_TextChanged({ $script:s.NetconPassword = (El "TbPass").Text.Trim(); Save })
(El "TbPort").Add_TextChanged({
  $n = 0
  if ([int]::TryParse((El "TbPort").Text.Trim(), [ref]$n) -and $n -ge 0) { $script:s.NetconPort = $n; Save }
})
# a port that is not a number goes back to the saved one when the field is left
(El "TbPort").Add_LostFocus({ (El "TbPort").Text = [string]$script:s.NetconPort })

# Enter = Play, Esc = back / close
$win.Add_PreviewKeyDown({
  param($sender, $e)
  # a key screen row waits for its key: every key goes there (Alt comes as System)
  if ($script:capture) {
    $e.Handled = $true
    $k = if ($e.Key -eq "System") { "$($e.SystemKey)" } else { "$($e.Key)" }
    if ($k -eq "Escape") { $script:capture.Content = Key-Label $script:capture.Tag.Key; $script:capture = $null; (El "KyMsg").Text = ""; return }
    $name = Cs2-KeyName $k
    if ($name) { Set-Key $script:capture.Tag $name } else { (El "KyMsg").Text = "Эту клавишу игра не привязывает: выбери другую (Esc — отмена)" }
    return
  }
  if ($e.OriginalSource -eq (El "TbSearch")) {
    # Enter takes the first map found, Esc clears the search, then leaves
    if ($e.Key -eq "Enter") {
      $first = (Pick-List).Children | Where-Object { $_.Visibility -eq "Visible" -and $script:tiles[$_].Map } | Select-Object -First 1
      if ($first) { Choose-Map $script:tiles[$first].Map; Show-Screen "main" }
      $e.Handled = $true; return
    }
    if ($e.Key -eq "Escape") {
      if ((El "TbSearch").Text) { (El "TbSearch").Text = "" } else { Show-Screen "main" }
      $e.Handled = $true; return
    }
    return
  }
  if ($e.OriginalSource -eq (El "TkSearch") -and $e.Key -eq "Escape") {
    if ((El "TkSearch").Text) { (El "TkSearch").Text = "" } else { Show-Screen "main" }
    $e.Handled = $true; return
  }
  if ($e.OriginalSource -eq (El "TbModSearch") -and $e.Key -eq "Escape") {
    if ((El "TbModSearch").Text) { (El "TbModSearch").Text = "" } else { Show-Screen "main" }
    $e.Handled = $true; return
  }
  if ($e.OriginalSource -is [Windows.Controls.TextBox]) {
    if ($e.Key -eq "Enter" -or $e.Key -eq "Escape") { [Windows.Input.Keyboard]::ClearFocus(); (El "Panel").Focus() | Out-Null; $e.Handled = $true }
    return
  }
  if ($e.Key -eq "Escape") { if ((Screen) -ne "main") { Show-Screen "main" } else { $win.Close() }; $e.Handled = $true }
  elseif ($e.Key -eq "Enter" -and (El "Main").Visibility -eq "Visible" -and (El "BtnPlay").IsEnabled) { Start-Play; $e.Handled = $true }
})

$win.Add_Loaded({
  (El "Panel").BeginAnimation([Windows.UIElement]::OpacityProperty, (Anim 0 1 200))
  (El "PanelShift").BeginAnimation([Windows.Media.TranslateTransform]::XProperty, (Anim -40 0 320 0 0.5))
  Start-Check
  Start-Previews   # in the background from the start, so the picker opens with pictures
  (El "TbCs2").ScrollToHorizontalOffset([double]::MaxValue)   # the end of a long path is the useful part
})

# any error left in a handler: logged and shown, the window stays (an unhandled one would close it)
$win.Dispatcher.Add_UnhandledException({
  param($sender, $e)
  $e.Handled = $true
  try {
    New-Item -ItemType Directory -Force $Data | Out-Null
    Add-Content (Join-Path $Data "launcher-error.log") "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') $($e.Exception)" -Encoding UTF8
    Show-Error "Ошибка: $($e.Exception.Message) (подробно в launcher-error.log)"
  } catch { }
})

# previews arriving from the background process: checked often while it runs
$script:prevTimer = New-Object Windows.Threading.DispatcherTimer
$script:prevTimer.Interval = [TimeSpan]::FromMilliseconds(200)
$script:prevTimer.Add_Tick({
  try {
    if ((El "Picker").Visibility -eq "Visible") { foreach ($t in @($script:tiles.Values)) { Set-TileImage $t } }
    if ((El "Mods").Visibility -eq "Visible") { foreach ($r in @($script:modRows.Values)) { Set-TileImage $r } }
    if (-not $script:prevProc -or $script:prevProc.HasExited) { $script:prevTimer.Stop(); $script:prevProc = $null; Update-MapCard; Update-ModsCard }
  } catch { }
})

$script:reportTimer = New-Object Windows.Threading.DispatcherTimer
$script:reportTimer.Interval = [TimeSpan]::FromMilliseconds(25)
$script:reportTimer.Add_Tick({ Complete-ReportArchive })

$timer = New-Object Windows.Threading.DispatcherTimer
$timer.Interval = [TimeSpan]::FromMilliseconds(1000)
$timer.Add_Tick({
  try { Refresh } catch { Show-Error $_.Exception.Message }
  Complete-ReportUpload
})
$timer.Start()

Load-Controls
Refresh
if (-not $script:s.Cs2Path) { Show-Screen "settings" }
elseif ($env:FAKEDEMO_SCREEN -eq "picker") { Open-Picker }
elseif ($env:FAKEDEMO_SCREEN -eq "takes") { Open-Takes }
elseif ($env:FAKEDEMO_SCREEN -eq "binds") { Open-Keys }
elseif ($env:FAKEDEMO_SCREEN) { Show-Screen $env:FAKEDEMO_SCREEN }
else { Show-Screen "main" }

# FAKEDEMO_SNAPSHOT=<png>: render the window once the animations settled and quit (layout checks)
if ($env:FAKEDEMO_SNAPSHOT) {
  $shot = New-Object Windows.Threading.DispatcherTimer
  $shot.Interval = [TimeSpan]::FromMilliseconds(1600)
  $shot.Add_Tick({
    $shot.Stop()
    $bmp = New-Object Windows.Media.Imaging.RenderTargetBitmap ([int]$win.ActualWidth), ([int]$win.ActualHeight), 96, 96, ([Windows.Media.PixelFormats]::Pbgra32)
    $v = New-Object Windows.Media.DrawingVisual   # dark desktop behind the glass
    $dc = $v.RenderOpen(); $dc.DrawRectangle("#2B3440", $null, (New-Object Windows.Rect 0, 0, $win.ActualWidth, $win.ActualHeight)); $dc.Close()
    $bmp.Render($v); $bmp.Render($win.Content)
    $enc = New-Object Windows.Media.Imaging.PngBitmapEncoder
    $enc.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp))
    $fs = [IO.File]::Create($env:FAKEDEMO_SNAPSHOT); $enc.Save($fs); $fs.Close()
    $win.Close()
  })
  $shot.Start()
}

[void]$win.ShowDialog()
$timer.Stop()
$script:reportTimer.Stop()
if ($script:reportArchive) {
  try { Receive-ReportArchive $script:reportArchive -Wait | Out-Null }
  catch { }   # the window is already closed; do not prompt or attempt upload
  finally { Close-ReportArchiveWorker $script:reportArchive }
}
if ($script:reportUpload) {
  $script:reportUpload.Client.Dispose()
  $script:reportUpload.Body.Dispose()
}
