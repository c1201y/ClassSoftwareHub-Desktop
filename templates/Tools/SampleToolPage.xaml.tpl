<Page x:Class="ClassSoftwareHub.Desktop.Pages.Tools.SampleToolPage" NavigationCacheMode="Disabled"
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
                <TextBlock Text="行数统计" FontSize="28" FontWeight="Bold" Margin="0,0,0,20"/>
                <TextBox x:Name="Input" Header="输入文本" AcceptsReturn="True"/>
                <Button Content="统计" Click="Count_Click"/>
                <TextBlock x:Name="Result" TextWrapping="Wrap"/>
            </StackPanel>
        </Grid>
    </ScrollViewer>
</Page>
