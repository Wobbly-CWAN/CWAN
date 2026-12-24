using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using CKAN.GUI.Attributes;
using CKAN.Instances;

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: "Your mods are off right now", with the reason and what can be done.
    /// Closing it means <see cref="ModsOffChoice.NotNow"/>.
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public sealed class ModsOffDialog : Form
    {
        /// <param name="headline">The first line, in bold</param>
        /// <param name="text">The rest of the message</param>
        /// <param name="first">What the button that repairs says</param>
        public ModsOffDialog(string headline, string text, string first)
        {
            Text            = Meta.ProductName;
            Icon            = EmbeddedImages.AppIcon;
            StartPosition   = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox     = false;
            MaximizeBox     = false;
            ShowInTaskbar   = false;
            AutoScaleMode   = AutoScaleMode.Dpi;
            AutoSize        = true;
            AutoSizeMode    = AutoSizeMode.GrowAndShrink;
            Padding         = new Padding(12);

            var layout = new TableLayoutPanel()
            {
                ColumnCount = 1,
                AutoSize    = true,
                Dock        = DockStyle.Fill,
            };
            var heading = new Label() { Name = "Heading" };
            var body    = new Label() { Name = "Body" };
            layout.Controls.Add(heading);
            layout.Controls.Add(body);
            var tryAgain  = AddButton(layout, "TryAgain", first, ModsOffChoice.TryAgain);
            var removeAll = AddButton(layout, "RemoveAll", Properties.Resources.MainInPlaceRemoveAll,
                                      ModsOffChoice.RemoveAll);
            var notNow    = AddButton(layout, "NotNow", Properties.Resources.MainInPlaceNotNow,
                                      ModsOffChoice.NotNow);
            tryAgain.Margin = new Padding(3, 8, 3, 3);

            Controls.Add(layout);
            AcceptButton = tryAgain;
            CancelButton = notNow;
            this.ScaleFonts();

            // Fonts first, then the texts: Mono keeps an auto-sized label's old height
            foreach (var (label, words) in new (Label, string)[]
                     {
                         (heading, headline),
                         (body,    text),
                     })
            {
                label.AutoSize    = true;
                label.UseMnemonic = false;
                label.MaximumSize = new Size(TextWidth, 0);
                label.Margin      = new Padding(3, 0, 3, 8);
                if (!Platform.IsMono)
                {
                    label.ScaleFonts();
                }
                if (label == heading)
                {
                    label.Font = new Font(label.Font, FontStyle.Bold);
                }
                label.Text = words;
            }
            // One height for all, set here: left to the layout, Windows makes them differ
            var buttons = new Button[] { tryAgain, removeAll, notNow };
            var height  = Math.Max(3 * Font.Height,
                                   buttons.Max(b => TextRenderer.MeasureText(
                                                        b.Text, b.Font,
                                                        new Size(TextWidth - (2 * ButtonPadding), int.MaxValue),
                                                        TextFormatFlags.WordBreak).Height
                                                    + (2 * ButtonPadding)));
            foreach (var button in buttons)
            {
                button.Size = new Size(TextWidth, height);
            }
            ActiveControl = tryAgain;
        }

        public ModsOffChoice Choice { get; private set; } = ModsOffChoice.NotNow;

        /// <summary>
        /// The first line and the rest. Somebody whose first install isn't done yet never
        /// had mods that could be off.
        /// </summary>
        public static (string headline, string text) Words(Problem problem, bool atPlay)
        {
            if (problem.FirstInstall)
            {
                return (Properties.Resources.MainInPlaceNotReadyHeadline,
                        InPlaceHealth.ModsOffText(new Problem(ProblemCode.T24), atPlay));
            }
            var headline = Properties.Resources.MainInPlaceModsOffHeadline;
            var text     = InPlaceHealth.ModsOffText(problem, atPlay);
            return (headline, text.StartsWith(headline) ? text.Substring(headline.Length).TrimStart()
                                                        : text);
        }

        /// <summary>The repairing button's name, which at Play says what it repairs</summary>
        public static string FirstButton(Problem problem, CheckQuestion question, bool atPlay)
            => problem.FirstInstall                   ? Properties.Resources.ManageGameInstancesFinish
               : !atPlay                                ? Properties.Resources.MainInPlaceTryAgain
               : question == CheckQuestion.UpdateToolkit ? Properties.Resources.MainInPlaceUpdateToolkit
                                                         : Properties.Resources.MainInPlacePutModsBack;

        [ForbidGUICalls]
        public static ModsOffChoice Choose(Form parent, Problem problem, CheckQuestion question, bool atPlay)
        {
            var choice = ModsOffChoice.NotNow;
            Util.Invoke(parent, () =>
            {
                var (headline, text) = Words(problem, atPlay);
                using (var dialog = new ModsOffDialog(headline, text, FirstButton(problem, question, atPlay)))
                {
                    dialog.ShowDialog(parent);
                    choice = dialog.Choice;
                }
            });
            return choice;
        }

        private Button AddButton(TableLayoutPanel layout, string name, string text, ModsOffChoice choice)
        {
            var button = new Button()
            {
                Name      = name,
                Text      = text,
                Anchor    = AnchorStyles.Left | AnchorStyles.Right,
                FlatStyle = FlatStyle.Flat,
            };
            button.Click += (s, e) =>
            {
                Choice = choice;
                Close();
            };
            layout.Controls.Add(button);
            return button;
        }

        private const int TextWidth     = 420;
        private const int ButtonPadding = 8;
    }
}
