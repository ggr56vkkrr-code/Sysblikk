using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Threading;
namespace Puls;

/// <summary>Knappen «Oppdater» vises når en ny versjon er klar. Gjør brukeren ingenting, installeres den når programmet lukkes.</summary>
public partial class MainWindow
{
    /// <summary>Brukeren trykket «Oppdater», og vil ha programmet opp igjen etterpå.</summary>
    public static bool RestartAfterUpdate { get; private set; }

    void InitUpdate()
    {
        VersionText.Text = $"Versjon {Updater.Current}";
        if (Program.Demo) return;
        Opened += (_, _) => _ = Task.Run(() => Updater.Run(() => _set.AutoUpdate, u => Dispatcher.UIThread.Post(() => ShowUpdate(u)), _stop.Token));
        Closing += (_, e) =>
        {
            // Windows kan stoppe installeren midt i når PC-en slås av. Da tas den ved neste start i stedet.
            if (e.CloseReason == WindowCloseReason.OSShutdown || !(_set.AutoUpdate || RestartAfterUpdate)) Updater.SkipOnExit = true;
        };
    }

    Updater.Update? _update;

    void ShowUpdate(Updater.Update u)
    {
        if (_update is null) UpdateButton.Click += (_, _) => StartUpdate();
        _update = u;
        UpdateButton.IsVisible = true;
        ToolTip.SetTip(UpdateButton, u.File is null
            ? $"Versjon {u.Version} er ute. Åpner nedlastingen i nettleseren"
            : $"Versjon {u.Version} er klar. Starter {App.DisplayName} på nytt nå. Ellers installeres den når du lukker programmet");
    }

    void StartUpdate()
    {
        if (_update!.File is null)
        {
            try { Process.Start(new ProcessStartInfo(_update.Page) { UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception) { }
            return;
        }
        RestartAfterUpdate = true;
        Close();
    }
}
