using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

// No network, no downloading language packs and no install until OK.
// Use a regular accessible dialog rather than the app's short custom dropdown.
internal sealed class LanguagePicker : Form
{
    readonly ListBox list;
    readonly Label heading;
    readonly Button accept, cancel;
    readonly string action;
    public string SelectedCode { get; private set; }

    public LanguagePicker(string current, bool install)
    {
        SelectedCode = L.Normalize(current);
        action = install ? "Next" : "Apply";
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(446, 377);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = MaximizeBox = false;
        Font = new Font("Segoe UI", 10f);
        BackColor = Color.FromArgb(23, 23, 27);
        ForeColor = Color.White;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        heading = new Label { Left = 20, Top = 17, Width = 410, Height = 35,
            Font = new Font("Segoe UI", 14f), AutoEllipsis = true };
        list = new ListBox { Left = 20, Top = 62, Width = 406, Height = 252,
            IntegralHeight = false, BackColor = Color.FromArgb(35, 35, 40), ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle, AccessibleName = "Language" };
        foreach (var item in L.Languages) list.Items.Add(item);
        accept = new Button { Left = 184, Top = 327, Width = 118, Height = 34,
            FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(57, 68, 85), ForeColor = Color.White,
            DialogResult = DialogResult.OK, AutoEllipsis = true };
        cancel = new Button { Left = 308, Top = 327, Width = 118, Height = 34,
            FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(41, 41, 45), ForeColor = Color.White,
            DialogResult = DialogResult.Cancel, AutoEllipsis = true };
        Controls.AddRange(new Control[] { heading, list, accept, cancel });
        AcceptButton = accept; CancelButton = cancel;
        list.SelectedIndexChanged += delegate { Preview(); };
        list.DoubleClick += delegate { if (list.SelectedIndex >= 0) { DialogResult = DialogResult.OK; Close(); } };
        list.SelectedIndex = Math.Max(0, L.Languages.ToList().FindIndex(x => x.Code == SelectedCode));
        Preview();
        Shown += delegate { list.Focus(); };
    }

    void Preview()
    {
        if (list.SelectedItem is L.Language language) SelectedCode = language.Code;
        string text = L.T("Choose a language", SelectedCode);
        Text = "ScreenRec – " + text;
        heading.Text = text;
        accept.Text = L.T(action, SelectedCode);
        cancel.Text = L.T("Cancel", SelectedCode);
        heading.RightToLeft = L.IsRtl(SelectedCode) ? RightToLeft.Yes : RightToLeft.No;
        accept.AccessibleName = accept.Text;
        cancel.AccessibleName = cancel.Text;
    }
}
