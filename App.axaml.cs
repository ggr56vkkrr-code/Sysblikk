using System.Reflection;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
namespace Puls;

public class App : Application
{
    /// <summary>Navnet brukeren ser. Settes med Product i Puls.csproj.</summary>
    public static string DisplayName { get; } = typeof(App).Assembly.GetCustomAttribute<AssemblyProductAttribute>()!.Product;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime d) d.MainWindow = new MainWindow();
        base.OnFrameworkInitializationCompleted();
    }
}
