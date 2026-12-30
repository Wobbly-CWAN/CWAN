using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using Autofac;

using CKAN.Configuration;
using CKAN.Versioning;

namespace CKAN.GUI
{
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public partial class ModInfo : UserControl
    {
        public ModInfo()
        {
            InitializeComponent();
            MetadataModuleNameTextBox.ScaleFonts();
            MetadataModuleAbstractLabel.ScaleFonts();
            MetadataModuleDescriptionTextBox.ScaleFonts();
            Contents.OnDownloadClick += gmod => OnDownloadClick?.Invoke(gmod);
            Relationships.ModuleDoubleClicked += mod => ModuleDoubleClicked?.Invoke(mod);
            // CWAN fork: the scroll bar coming or going can wrap the Metadata values differently
            Metadata.WantedHeightChanged += () =>
            {
                if (wide && IsHandleCreated && !IsDisposed)
                {
                    BeginInvoke(new Action(FitDescription));
                }
            };
            tagsLabelsLinkList.ShowHideTag += t => ShowHideTag?.Invoke(t);
            tagsLabelsLinkList.AddRemoveModuleLabel += l => AddRemoveModuleLabel?.Invoke(l);
            // CWAN fork (D47)
            InitScreenshotStrip();
            InitWhatsNew();
            InitHowTo();
        }

        /// <summary>
        /// CWAN fork: the details page's kind, whose header has the name already
        /// </summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        internal bool Wide
        {
            get => wide;
            set
            {
                wide = value;
                // CWAN fork: the page scrolls when the window is too short for it
                AutoScroll = value;
                MetadataModuleNameTextBox.Visible = !value;
                ModInfoTable.RowStyles[0] = value ? new RowStyle(SizeType.Absolute, 0)
                                                  : new RowStyle(SizeType.AutoSize, 20F);
            }
        }

        private bool wide;
        /// <summary>CWAN fork: the height the page needs before it scrolls</summary>
        private int  pageNeed;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public GUIMod? SelectedModule
        {
            set
            {
                if (value != null
                    && manager?.CurrentInstance?.VersionCriteria()
                       is GameVersionCriteria crit)
                {
                    ModInfoTabControl.Enabled = true;
                    UpdateHeaderInfo(value, crit);
                }
                else
                {
                    ModInfoTabControl.Enabled = false;
                }
                if (value != selectedModule)
                {
                    // CWAN fork: another mod starts with the short text again
                    if (value?.Identifier != selectedModule?.Identifier)
                    {
                        whatsNewAll = false;
                    }
                    selectedModule = value;
                    // CWAN fork: a new mod starts at the top of the page
                    if (wide)
                    {
                        AutoScrollPosition = Point.Empty;
                    }
                    LoadTab(value);
                    // CWAN fork (D47)
                    UpdateScreenshots(value);
                    UpdateWhatsNew(value);
                    UpdateHowTo(value);
                }
            }
            get => selectedModule;
        }

        public void SwitchTab(string name)
        {
            ModInfoTabControl.SelectedTab = ModInfoTabControl.TabPages[name];
        }

        public event Action<GUIMod>?            OnDownloadClick;
        public event Action<SavedSearch, bool>? OnChangeFilter;
        public event Action<CkanModule>?        ModuleDoubleClicked;
        public event Action<ModuleTag>?         ShowHideTag;
        public event Action<ModuleLabel>?       AddRemoveModuleLabel;

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (wide)
            {
                FitReadingWidth();
                RefitThumbs();
            }
            ModInfoTable.RowStyles[1].Height = ModInfoTable.Padding.Vertical
                                               + ModInfoTable.Margin.Vertical
                                               + tagsLabelsLinkList.TagsHeight;
            FitDescription();
        }

        // CWAN fork: on the wide page, text lines stop at about 900 px (at 100%)
        private void FitReadingWidth()
        {
            var s    = IsHandleCreated ? Util.ScaleOf(this) * Util.TextScaleFactor : 1;
            var cell = ModInfoTable.Width - ModInfoTable.Padding.Horizontal;
            foreach (var c in new Control[] { MetadataModuleAbstractLabel, MetadataModuleDescriptionTextBox,
                                              WhatsNewLabel, HowTo })
            {
                var m     = c.Margin;
                var extra = Math.Max(0, cell - (2 * m.Left) - (int)Math.Round(900 * s));
                // The what's-new text keeps off the pictures, unless its button does that
                var below = c != WhatsNewLabel ? m.Bottom
                          : whatsNewCut        ? 0
                          :                      (int)Math.Round(8 * s);
                var want  = new Padding(m.Left, m.Top, m.Left + extra, below);
                if (m != want)
                {
                    c.Margin = want;
                }
            }
            FitWhatsNewButton(s);
        }

        // CWAN fork: opening the full what's-new text must not move the page
        protected override Point ScrollToControl(Control activeControl)
            => holdScroll ? DisplayRectangle.Location : base.ScrollToControl(activeControl);

        private GUIMod? selectedModule;

        private void LoadTab(GUIMod? gm)
        {
            switch (ModInfoTabControl.SelectedTab?.Name)
            {
                case "MetadataTabPage":
                    if (gm != null)
                    {
                        Metadata.UpdateModInfo(gm);
                    }
                    break;

                case "ContentTabPage":
                    Contents.SelectedModule = gm;
                    break;

                case "RelationshipTabPage":
                    Relationships.SelectedModule = gm;
                    break;

                case "VersionsTabPage":
                    Versions.SelectedModule = gm;
                    if (Platform.IsMono)
                    {
                        // Workaround: make sure the ListView headers are drawn
                        Versions.ForceRedraw();
                    }
                    break;
            }
            if (wide)
            {
                FitDescription();
            }
        }

        // When switching tabs ensure that the resulting tab is updated.
        private void ModInfoTabControl_SelectedIndexChanged(object? sender, EventArgs? e)
        {
            if (SelectedModule != null)
            {
                LoadTab(SelectedModule);
            }
        }

        private static GameInstanceManager? manager => Main.Instance?.Manager;

        private int TextBoxStringHeight(TextBox tb)
            => tb.Padding.Vertical + tb.Margin.Vertical
                + Math.Max(tb.CreateGraphics().StringHeight(tb.Text, tb.Font,
                                                            tb.Width - tb.Padding.Horizontal - tb.Margin.Horizontal),
                           // CWAN fork (D112): measuring comes out short for longer texts,
                           // so count the lines the text box really made
                           (tb.GetLineFromCharIndex(tb.TextLength) + 1) * tb.Font.Height);

        // CWAN fork: what the open tab needs, tab strip included. 0 = the usual 15 lines will do
        private int TabNeed()
        {
            var page  = ModInfoTabControl.SelectedTab;
            var inner = page?.Name switch
            {
                "MetadataTabPage" => Metadata.WantedHeight,
                "VersionsTabPage" => Versions.WantedHeight,
                _                 => 0,
            };
            return page == null || inner == 0
                ? 0
                : inner + page.Padding.Vertical
                  + Math.Max(0, ModInfoTabControl.Height - ModInfoTabControl.DisplayRectangle.Height);
        }

        /// <summary>CWAN fork: wheel steps for the details page, three lines each</summary>
        internal void ScrollPage(int delta)
        {
            if (!wide || !VScroll || delta == 0)
            {
                return;
            }
            var y = -AutoScrollPosition.Y - Math.Sign(delta) * 3 * MetadataModuleDescriptionTextBox.Font.Height;
            AutoScrollPosition = new Point(0, Math.Max(0, y));
        }

        /// <summary>
        /// CWAN fork (D112): give the description the height it needs, but leave room for the tabs.
        /// If it needs more than that, it scrolls. If there's still too little room,
        /// the screenshots go until the window is larger.
        /// </summary>
        private void FitDescription()
        {
            // Resized while being constructed
            if (ScreenshotStrip == null)
            {
                return;
            }
            var box    = MetadataModuleDescriptionTextBox;
            var height = FittedDescriptionHeight(out bool scroll, out bool strip);
            if (scroll != (box.ScrollBars == ScrollBars.Vertical))
            {
                box.ScrollBars = scroll ? ScrollBars.Vertical : ScrollBars.None;
                // The scroll bar takes some width, so the lines can break differently
                height = FittedDescriptionHeight(out _, out strip);
            }
            box.Height = height;
            ScreenshotStrip.Visible = strip;
            ModInfoTable.RowStyles[ModInfoTable.GetRow(ScreenshotStrip)].Height = strip ? StripHeight : 0;
            if (wide)
            {
                var min = new Size(0, pageNeed > ClientSize.Height ? pageNeed : 0);
                if (AutoScrollMinSize != min)
                {
                    AutoScrollMinSize = min;
                }
            }
        }

        private int FittedDescriptionHeight(out bool scroll, out bool strip)
        {
            var box = MetadataModuleDescriptionTextBox;
            // In lines, so they grow with the font
            var tabsLeast = 5  * box.Font.Height;
            // Relationships has a legend at the bottom, and its list needs room above that
            var tabsGood  = 15 * box.Font.Height;

            // The rows above depend on how the abstract wraps
            ModInfoTable.PerformLayout();
            if (HowTo.Fit())
            {
                ModInfoTable.PerformLayout();
            }
            var news = NewsHeight;
            var room = ClientSize.Height - ModInfoTable.GetRowHeights().Take(4).Sum()
                                         - box.Margin.Vertical;
            var full = TextBoxStringHeight(box);
            // All of a delisting notice, or the first lines of an ordinary description
            var least = Math.Min(full, box.Margin.Vertical
                                       + (Math.Max(4, noticeLength == 0
                                                          ? 0
                                                          : box.GetLineFromCharIndex(noticeLength - 1) + 1)
                                          * box.Font.Height));
            if (wide)
            {
                tabsGood  = Math.Max(tabsGood, TabNeed());
                // CWAN fork: the page scrolls rather than squeeze the tabs or drop its pictures
                var top   = ModInfoTable.GetRowHeights().Take(4).Sum() + box.Margin.Vertical;
                strip     = stripWanted;
                pageNeed  = top + least + news + (strip ? StripHeight : 0) + tabsGood;
                room      = Math.Max(ClientSize.Height, pageNeed) - top;
                tabsLeast = tabsGood;
            }
            else
            {
                strip = stripWanted && room - StripHeight - least >= tabsLeast;
            }
            if (strip)
            {
                room -= StripHeight;
            }
            room -= news;
            var height = Math.Max(box.Font.Height,
                                  Math.Min(Math.Min(full, Math.Max(least, room - tabsGood)),
                                           room - tabsLeast));
            scroll = height < full;
            return height;
        }

        // How much of the description box's text is about delisting
        private int noticeLength = 0;

        private void UpdateHeaderInfo(GUIMod gmod, GameVersionCriteria crit)
        {
            var module = gmod.Module;
            Util.Invoke(this, () =>
            {
                ModInfoTabControl.SuspendLayout();

                MetadataModuleNameTextBox.Text = module.name;
                UpdateTagsAndLabels(module);
                MetadataModuleAbstractLabel.Text = module.@abstract.Replace("&", "&&");
                // CWAN fork (D112): what happened to a delisted mod comes first
                var notice = WithNewLines(DelistedNoticeFor(gmod));
                noticeLength = notice.Length;
                MetadataModuleDescriptionTextBox.Text =
                    string.Join(Environment.NewLine + Environment.NewLine,
                                new string[] { notice, WithNewLines(module.description) }
                                    .Where(t => t.Length > 0));
                FitDescription();

                // Set/reset alert icons to show a user why a mod is incompatible
                RelationshipTabPage.ImageKey = "";
                VersionsTabPage.ImageKey     = "";
                if (gmod.IsIncompatible)
                {
                    var pageToAlert = module.IsCompatible(crit) ? RelationshipTabPage : VersionsTabPage;
                    pageToAlert.ImageKey = "Stop";
                }
                if (manager?.CurrentInstance is GameInstance inst)
                {
                    var filters = ServiceLocator.Container.Resolve<IConfiguration>()
                                                          .GetGlobalInstallFilters(inst.Game)
                                                          .Concat(inst.InstallFilters)
                                                          .ToHashSet();
                    ContentTabPage.ImageKey = ModuleLabels.IgnoreMissingIdentifiers(inst)
                                                          .Contains(gmod.Identifier)
                                              || (gmod.InstalledMod?.AllFilesExist(inst, filters)
                                                                   ?? true)
                                                  ? ""
                                                  : "Stop";
                }

                ModInfoTabControl.ResumeLayout();
            });
        }

        private static string WithNewLines(string? text)
            => text?.Replace("\r\n", "\n").Replace("\n", Environment.NewLine) ?? "";

        private static string DelistedNoticeFor(GUIMod gmod)
        {
            var module = gmod.Module;
            var notices = new List<string>();
            if (gmod.Delisted is { } why)
            {
                notices.Add(gmod.IsInstalled ? why.Notice(module.name)
                                             : why.CantInstall());
            }
            else if (!gmod.IsInstalled
                     && manager?.CurrentInstance is GameInstance inst
                     && DelistedMods.ForGame(inst.Game) is { } delisted)
            {
                var repoData = ServiceLocator.Container.Resolve<RepositoryDataManager>();
                var registry = RegistryManager.Instance(inst, repoData).registry;
                notices.AddRange(delisted.Missing(module, registry, repoData)
                                         .Select(m => m.why.Needed()));
            }
            // CWAN fork: say why there's no box
            if (notices.Count == 0
                && gmod is { IsIncompatible: true, IsInstalled: false }
                && manager?.CurrentInstance is GameInstance current
                && RegistryManager.Instance(current, ServiceLocator.Container.Resolve<RepositoryDataManager>())
                                  .registry.WhyNotInstallable(current, gmod.Identifier) is string reason)
            {
                notices.Add(reason);
            }
            return string.Join("\n\n", notices);
        }

        private static ModuleLabelList ModuleLabels => ModuleLabelList.ModuleLabels;

        private void UpdateTagsAndLabels(CkanModule mod)
        {
            if (manager?.CurrentInstance is GameInstance inst)
            {
                var registry = RegistryManager.Instance(inst, ServiceLocator.Container.Resolve<RepositoryDataManager>())
                                              .registry;
                tagsLabelsLinkList.UpdateTagsAndLabels(
                    registry?.Tags
                             .Where(t => t.Value.ModuleIdentifiers.Contains(mod.identifier))
                             .OrderBy(t => t.Key)
                             .Select(t => t.Value),
                    ModuleLabels?.LabelsFor(inst.Name)
                                 .Where(l => l.ContainsModule(inst.Game, mod.identifier))
                                 .OrderBy(l => l.Name));
                Util.Invoke(tagsLabelsLinkList, () =>
                {
                    ModInfoTable.RowStyles[1].Height = ModInfoTable.Padding.Vertical
                                                       + ModInfoTable.Margin.Vertical
                                                       + tagsLabelsLinkList.TagsHeight;
                });
            }
        }


        private void tagsLabelsLinkList_TagClicked(ModuleTag tag, bool merge)
            => OnChangeFilter?.Invoke(ModList.FilterToSavedSearch(Main.Instance!.CurrentInstance!,
                                                                  GUIModFilter.Tag, ModuleLabelList.ModuleLabels,
                                                                  tag, null),
                                      merge);

        private void tagsLabelsLinkList_LabelClicked(ModuleLabel label, bool merge)
            => OnChangeFilter?.Invoke(ModList.FilterToSavedSearch(Main.Instance!.CurrentInstance!,
                                                                  GUIModFilter.CustomLabel, ModuleLabelList.ModuleLabels,
                                                                  null, label),
                                      merge);

        private void Metadata_OnChangeFilter(SavedSearch search, bool merge)
        {
            OnChangeFilter?.Invoke(search, merge);
        }
    }
}
