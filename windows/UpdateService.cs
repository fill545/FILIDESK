using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using Velopack;
using Velopack.Sources;

internal static class UpdateService
{
    private static bool checking;

    public static async Task CheckOnStartupAsync(Form owner, Action beforeRestart)
    {
        if (checking) return;
        checking = true;
        try
        {
            if (UpdateConfig.GitHubRepositoryUrl.Contains("OWNER/REPO"))
            {
                FiliLog.Write("[UPDATE] Repository GitHub non configurato: controllo saltato");
                return;
            }

            UpdateManager manager = new UpdateManager(
                new GithubSource(UpdateConfig.GitHubRepositoryUrl, null, false));

            if (!manager.IsInstalled)
            {
                FiliLog.Write("[UPDATE] Copia non installata con Velopack: controllo saltato");
                return;
            }

            FiliLog.Write("[UPDATE] Controllo aggiornamenti su GitHub Releases");
            UpdateInfo update = await manager.CheckForUpdatesAsync();
            if (update == null)
            {
                FiliLog.Write("[UPDATE] Nessun aggiornamento disponibile");
                MessageBox.Show(owner,
                    "FILIDESK è aggiornata.",
                    "FILIDESK",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            string version = update.TargetFullRelease.Version.ToString();
            FiliLog.Write("[UPDATE] Nuova versione disponibile: " + version);
            using (UpdateDialog dialog = new UpdateDialog(version))
            {
                bool postponed = true;
                dialog.UpdateClicked += async delegate
                {
                    postponed = false;
                    try
                    {
                        dialog.SetDownloading(0);
                        await manager.DownloadUpdatesAsync(update, progress =>
                        {
                            if (!dialog.IsDisposed)
                            {
                                dialog.BeginInvoke(new Action(delegate
                                {
                                    dialog.SetDownloading(progress);
                                }));
                            }
                        });
                        FiliLog.Write("[UPDATE] Download completato: installazione e riavvio");
                        dialog.SetInstalling();
                        Application.DoEvents();
                        if (beforeRestart != null) beforeRestart();
                        manager.ApplyUpdatesAndRestart(update.TargetFullRelease);
                    }
                    catch (Exception ex)
                    {
                        FiliLog.Write("[ERRORE] Download/installazione aggiornamento: " +
                            ex.GetType().Name + " " + ex.Message);
                        MessageBox.Show(dialog,
                            "Aggiornamento non riuscito. Riprova più tardi.",
                            "FILIDESK",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Warning);
                        dialog.Close();
                    }
                };
                dialog.ShowDialog(owner);
                if (postponed)
                    FiliLog.Write("[UPDATE] Aggiornamento rimandato dall utente");
            }
        }
        catch (Exception ex)
        {
            FiliLog.Write("[ERRORE] Aggiornamento: " + ex.GetType().Name + " " + ex.Message);
        }
        finally
        {
            checking = false;
        }
    }
}

internal sealed class UpdateDialog : Form
{
    public event EventHandler UpdateClicked;

    private readonly Label title;
    private readonly Label message;
    private readonly Button updateButton;
    private readonly Button laterButton;
    private readonly ProgressBar progress;

    public UpdateDialog(string version)
    {
        Text = "FILIDESK";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(420, 210);
        BackColor = Color.White;
        Font = new Font("Segoe UI", 10F);

        title = new Label
        {
            Text = "Nuova versione " + version,
            Font = new Font("Segoe UI", 17F, FontStyle.Bold),
            ForeColor = Color.FromArgb(11, 18, 32),
            AutoSize = false,
            Bounds = new Rectangle(28, 24, 364, 36)
        };
        message = new Label
        {
            Text = "È disponibile un aggiornamento di FILIDESK.",
            ForeColor = Color.FromArgb(71, 85, 105),
            AutoSize = false,
            Bounds = new Rectangle(28, 66, 364, 28)
        };
        progress = new ProgressBar
        {
            Bounds = new Rectangle(28, 104, 364, 8),
            Minimum = 0,
            Maximum = 100,
            Visible = false
        };
        updateButton = new Button
        {
            Text = "Aggiorna ora",
            Bounds = new Rectangle(236, 142, 156, 42),
            BackColor = Color.FromArgb(15, 98, 254),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat
        };
        updateButton.Click += delegate
        {
            if (UpdateClicked != null) UpdateClicked(this, EventArgs.Empty);
        };
        updateButton.FlatAppearance.BorderSize = 0;
        laterButton = new Button
        {
            Text = "Più tardi",
            Bounds = new Rectangle(112, 142, 112, 42),
            BackColor = Color.FromArgb(241, 245, 249),
            ForeColor = Color.FromArgb(11, 18, 32),
            FlatStyle = FlatStyle.Flat,
            DialogResult = DialogResult.Cancel
        };
        laterButton.FlatAppearance.BorderSize = 0;

        Controls.Add(title);
        Controls.Add(message);
        Controls.Add(progress);
        Controls.Add(updateButton);
        Controls.Add(laterButton);
        AcceptButton = updateButton;
        CancelButton = laterButton;
    }

    public void SetDownloading(int percent)
    {
        if (percent < 0) percent = 0;
        if (percent > 100) percent = 100;
        title.Text = "Download aggiornamento";
        message.Text = percent + "%";
        progress.Value = percent;
        progress.Visible = true;
        updateButton.Visible = false;
        laterButton.Visible = false;
        ControlBox = false;
    }

    public void SetInstalling()
    {
        title.Text = "Installazione aggiornamento";
        message.Text = "FILIDESK si riavvierà automaticamente.";
        progress.Style = ProgressBarStyle.Marquee;
        progress.Visible = true;
    }
}
