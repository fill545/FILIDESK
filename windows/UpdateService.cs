using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using Velopack;
using Velopack.Sources;

internal static class UpdateService
{
    private static bool checking;
    private static Task<UpdateInfo> pendingCheck;
    private static UpdateManager pendingManager;

    public static void BeginCheck()
    {
        try
        {
            if (pendingCheck != null) return;
            if (UpdateConfig.GitHubRepositoryUrl.Contains("OWNER/REPO")) return;
            pendingManager = new UpdateManager(
                new GithubSource(UpdateConfig.GitHubRepositoryUrl, null, false));
            if (!pendingManager.IsInstalled) { pendingManager = null; return; }
            FiliLog.Write("[UPDATE] Controllo aggiornamenti su GitHub Releases");
            pendingCheck = pendingManager.CheckForUpdatesAsync();
        }
        catch (Exception ex)
        {
            FiliLog.Write("[ERRORE] Avvio controllo aggiornamenti: " + ex.GetType().Name + " " + ex.Message);
            pendingCheck = null;
            pendingManager = null;
        }
    }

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

            BeginCheck();
            if (pendingManager == null || pendingCheck == null)
            {
                FiliLog.Write("[UPDATE] Copia non installata con Velopack: controllo saltato");
                return;
            }
            UpdateManager manager = pendingManager;
            UpdateInfo update = await pendingCheck;
            if (update == null)
            {
                FiliLog.Write("[UPDATE] Nessun aggiornamento disponibile");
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
    private readonly Label versionPill;
    private readonly Button updateButton;
    private readonly Button laterButton;
    private readonly Panel progressTrack;
    private readonly Panel progressFill;
    private Point dragOffset;
    private bool dragging;

    private static readonly Color Navy = Color.FromArgb(11, 18, 32);
    private static readonly Color Blue = Color.FromArgb(15, 98, 254);
    private static readonly Color BlueDark = Color.FromArgb(11, 83, 214);
    private static readonly Color Grey = Color.FromArgb(91, 107, 127);
    private static readonly Color Light = Color.FromArgb(242, 245, 249);
    private static readonly Color Border = Color.FromArgb(225, 232, 240);

    public UpdateDialog(string version)
    {
        Text = "FILIDESK";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(460, 332);
        BackColor = Color.White;
        Font = new Font("Segoe UI", 10F);
        Region = RoundedRegion(ClientRectangle, 30);

        Panel header = new Panel { Bounds = new Rectangle(0, 0, 460, 86), BackColor = Color.White };
        header.Paint += delegate(object sender, PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (SolidBrush well = new SolidBrush(Light))
            using (System.Drawing.Drawing2D.GraphicsPath pill = RoundedPath(new Rectangle(28, 24, 158, 44), 22))
                e.Graphics.FillPath(well, pill);
            using (SolidBrush navy = new SolidBrush(Navy))
                e.Graphics.FillEllipse(navy, 36, 32, 28, 28);
            using (Font f = new Font("Segoe UI", 13F, FontStyle.Bold))
            using (SolidBrush white = new SolidBrush(Color.White))
                e.Graphics.DrawString("F", f, white, 44, 36);
            using (SolidBrush blue = new SolidBrush(Blue))
                e.Graphics.FillEllipse(blue, 56, 52, 5, 5);
            using (Font brand = new Font("Segoe UI", 12F, FontStyle.Bold))
            {
                e.Graphics.DrawString("FILI", brand, new SolidBrush(Navy), 72, 36);
                e.Graphics.DrawString("DESK", brand, new SolidBrush(Blue), 112, 36);
            }
        };
        header.MouseDown += StartDrag;
        header.MouseMove += DragMove;
        header.MouseUp += delegate { dragging = false; };

        versionPill = new Label
        {
            Text = "v" + version,
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            ForeColor = Blue,
            BackColor = Color.FromArgb(238, 244, 255),
            TextAlign = ContentAlignment.MiddleCenter,
            Bounds = new Rectangle(356, 32, 76, 28)
        };
        versionPill.Region = RoundedRegion(new Rectangle(0, 0, 76, 28), 14);

        title = new Label
        {
            Text = "Nuova versione " + version,
            Font = new Font("Segoe UI", 22F, FontStyle.Bold),
            ForeColor = Navy,
            AutoSize = false,
            Bounds = new Rectangle(32, 104, 396, 42)
        };
        message = new Label
        {
            Text = "È disponibile un aggiornamento di FILIDESK.\nScaricalo ora: al termine l'app si riavvia da sola.",
            ForeColor = Grey,
            Font = new Font("Segoe UI", 10.5F),
            AutoSize = false,
            Bounds = new Rectangle(32, 150, 396, 50)
        };

        progressTrack = new Panel
        {
            Bounds = new Rectangle(32, 212, 396, 12),
            BackColor = Light,
            Visible = false
        };
        progressTrack.Region = RoundedRegion(new Rectangle(0, 0, 396, 12), 6);
        progressFill = new Panel
        {
            Bounds = new Rectangle(0, 0, 0, 12),
            BackColor = Blue
        };
        progressTrack.Controls.Add(progressFill);

        laterButton = MakeButton("Più tardi", new Rectangle(158, 248, 126, 52), Light, Navy, Border);
        laterButton.DialogResult = DialogResult.Cancel;
        updateButton = MakeButton("Aggiorna ora", new Rectangle(296, 248, 132, 52), Blue, Color.White, Blue);
        updateButton.Font = new Font("Segoe UI", 10.5F, FontStyle.Bold);
        updateButton.Click += delegate
        {
            if (UpdateClicked != null) UpdateClicked(this, EventArgs.Empty);
        };
        updateButton.MouseEnter += delegate { updateButton.BackColor = BlueDark; };
        updateButton.MouseLeave += delegate { updateButton.BackColor = Blue; };
        laterButton.MouseEnter += delegate { laterButton.BackColor = Color.FromArgb(238, 244, 255); };
        laterButton.MouseLeave += delegate { laterButton.BackColor = Light; };

        Controls.Add(header);
        Controls.Add(versionPill);
        versionPill.BringToFront();
        Controls.Add(title);
        Controls.Add(message);
        Controls.Add(progressTrack);
        Controls.Add(laterButton);
        Controls.Add(updateButton);
        AcceptButton = updateButton;
        CancelButton = laterButton;
    }

    private Button MakeButton(string text, Rectangle bounds, Color back, Color fore, Color border)
    {
        Button button = new Button
        {
            Text = text,
            Bounds = bounds,
            BackColor = back,
            ForeColor = fore,
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand
        };
        button.FlatAppearance.BorderColor = border;
        button.FlatAppearance.BorderSize = 1;
        button.Region = RoundedRegion(new Rectangle(0, 0, bounds.Width, bounds.Height), bounds.Height / 2);
        return button;
    }

    private void StartDrag(object sender, MouseEventArgs e)
    {
        dragging = true;
        dragOffset = e.Location;
    }

    private void DragMove(object sender, MouseEventArgs e)
    {
        if (!dragging) return;
        Point screen = PointToScreen(e.Location);
        Location = new Point(screen.X - dragOffset.X, screen.Y - dragOffset.Y);
    }

    private static System.Drawing.Drawing2D.GraphicsPath RoundedPath(Rectangle rect, int radius)
    {
        System.Drawing.Drawing2D.GraphicsPath path = new System.Drawing.Drawing2D.GraphicsPath();
        int d = radius * 2;
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static Region RoundedRegion(Rectangle rect, int radius)
    {
        using (System.Drawing.Drawing2D.GraphicsPath path = RoundedPath(rect, radius))
            return new Region(path);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using (Pen pen = new Pen(Border))
        using (System.Drawing.Drawing2D.GraphicsPath path = RoundedPath(new Rectangle(0, 0, Width - 1, Height - 1), 22))
            e.Graphics.DrawPath(pen, path);
    }

    public void SetDownloading(int percent)
    {
        if (percent < 0) percent = 0;
        if (percent > 100) percent = 100;
        title.Text = "Download aggiornamento";
        message.Text = "Scaricamento in corso: " + percent + "%";
        progressFill.Width = 396 * percent / 100;
        progressTrack.Visible = true;
        updateButton.Visible = false;
        laterButton.Visible = false;
        ControlBox = false;
    }

    public void ShowUpdated()
    {
        title.Text = "FILIDESK è aggiornata";
        message.Text = "Hai già l'ultima versione disponibile.";
        laterButton.Visible = false;
        updateButton.Text = "OK";
        updateButton.DialogResult = DialogResult.OK;
    }

    public void SetInstalling()
    {
        title.Text = "Installazione aggiornamento";
        message.Text = "FILIDESK si riavvierà automaticamente.";
        progressFill.Width = 396;
        progressTrack.Visible = true;
    }
}
