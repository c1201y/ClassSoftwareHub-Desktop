<Page x:Class="ClassSoftwareHub.Desktop.Pages.SamplePage" NavigationCacheMode="Disabled"
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
    xmlns:controls="using:CommunityToolkit.WinUI.Controls">
    <ScrollViewer VerticalScrollBarVisibility="Auto">
        <Grid Margin="24,36,24,44">
            <Grid.ColumnDefinitions>
                <ColumnDefinition Width="24"/>
                <ColumnDefinition Width="*"/>
                <ColumnDefinition Width="24"/>
            </Grid.ColumnDefinitions>
            <StackPanel Grid.Column="1" MaxWidth="960" Spacing="4">
                <TextBlock Text="统计偏好" FontSize="28" FontWeight="Bold" Margin="0,0,0,20"/>
                <controls:SettingsCard Header="统计时包含空行">
                    <ToggleSwitch x:Name="IncludeEmpty" OnContent="开" OffContent="关"/>
                </controls:SettingsCard>
            </StackPanel>
        </Grid>
    </ScrollViewer>
</Page>
