using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Forms;

using CKAN.Versioning;

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: the queue of waiting changes next to or below the mod list
    /// </summary>
    public partial class Main
    {
        /// <summary>
        /// Where the notice bars go among the window's controls: after the panel and
        /// the queue, so they keep the full width
        /// </summary>
        private const int noticeBarIndex = 3;

        private void InitQueue()
        {
            queuePanel = new QueuePanel()
            {
                Dock     = DockStyle.Right,
                TabIndex = 2,
                Visible  = false,
            };
            queueStrip = new QueueStrip()
            {
                Dock     = DockStyle.Bottom,
                TabIndex = 3,
                Visible  = false,
            };
            Controls.Add(queuePanel);
            Controls.Add(queueStrip);
            // Docking goes from the last control to the first
            Controls.SetChildIndex(splitContainer1, 0);
            Controls.SetChildIndex(queuePanel, 1);
            Controls.SetChildIndex(queueStrip, 2);

            queuePanel.IconSource = ManageMods.IconFor;
            queuePanel.Apply     += ApplyQueue;
            queueStrip.Apply     += ApplyQueue;
            queuePanel.Undo      += QueuePanel_Undo;
            queuePanel.ClearAll  += () => ManageMods.ClearChangeSet();
            queuePanel.HideQueue += HideQueue;
            queueStrip.ShowQueue += ShowQueue;
            ManageMods.ShowQueue += ShowQueue;
            ManageMods.ApplyChangeSet += changes => ApplyQueue();
            ManageMods.IconsChanged   += () =>
            {
                UpdateQueueIcons();
                queuePanel.RefreshIcons();
            };
            LoadQueue(null, null);
        }

        private void UpdateQueueIcons()
        {
            if (queuePanel != null)
            {
                queuePanel.IconSize  = ManageMods.IconSize;
                queuePanel.ShowIcons = ManageMods.HasMedia;
            }
        }

        private void LoadQueue(List<ModChange>? changes, Dictionary<CkanModule, string>? conflicts)
        {
            if (queuePanel == null || queueStrip == null)
            {
                return;
            }
            var labels = CurrentInstance == null
                             ? new List<ModuleLabel>()
                             : ModuleLabelList.ModuleLabels.LabelsFor(CurrentInstance.Name)
                                                           .Where(l => l.AlertOnInstall)
                                                           .ToList();
            var model = QueueModel.Build(changes, conflicts, labels, CurrentInstance?.Game,
                                         ManageMods.InstalledVersionOf,
                                         m => Manager?.Cache?.IsMaybeCachedZip(m) ?? false);
            queueModel = model;
            if (changes is not { Count: > 0 })
            {
                queueOpened = false;
            }
            var hadFocus = queuePanel.ContainsFocus;
            UpdateQueueIcons();
            queuePanel.Load(model);
            queueStrip.Load(model);
            UpdateSidePanels();
            if (hadFocus && (model.Own.Count + model.Along.Count == 0))
            {
                FocusListOrPage();
            }
            ManageMods.SetQueue(model);
            RefreshDetailsActions();
        }

        /// <summary>
        /// The only place that shows and hides the mod details and the queue
        /// </summary>
        private void UpdateSidePanels()
        {
            if (updatingSidePanels || splitContainer1 == null)
            {
                return;
            }
            updatingSidePanels = true;
            try
            {
                if (!queueReady || queuePanel == null || queueStrip == null)
                {
                    SetDetailsShown(wantDetails);
                    return;
                }
                if (WindowState == FormWindowState.Minimized)
                {
                    return;
                }
                var s = Util.ScaleOf(this) * Util.TextScaleFactor;
                if (detailsWidth <= 0)
                {
                    detailsWidth = (int)Math.Round(320 * s);
                }
                if (!splitContainer1.Panel2Collapsed)
                {
                    detailsWidth = splitContainer1.Width - splitContainer1.SplitterDistance
                                                         - splitContainer1.SplitterWidth;
                }
                var width      = ClientSize.Width;
                var queueWidth = Math.Min((int)Math.Round(280 * s), (int)(width * 0.35));
                // The list and the details page have the queue beside them, never the side details
                var onModList  = MainTabControl.SelectedTab == ManageModsTabPage || DetailsPageSelected;
                var sideDetails = wantDetails && !onModList;
                var changes    = ManageMods.PendingChangeSet.Count;
                var (mode, details) = QueueLayout.For(width, detailsWidth, queueWidth, s, onModList,
                                                      sideDetails, changes, queueOpened);
                var roomy = QueueLayout.For(width, detailsWidth, queueWidth, s, onModList,
                                            sideDetails, changes, false)
                                       .mode == QueueMode.Column;

                SuspendLayout();
                if (!details)
                {
                    SetDetailsShown(false);
                }
                queuePanel.ApplyScale(s);
                queueStrip.ApplyScale(s);
                queuePanel.Width   = queueWidth;
                queuePanel.Narrow  = !roomy;
                queuePanel.Visible = mode == QueueMode.Column;
                queueStrip.Visible = mode == QueueMode.Strip;
                if (details)
                {
                    SetDetailsShown(true);
                }
                ResumeLayout(true);
            }
            finally
            {
                updatingSidePanels = false;
            }
        }

        /// <summary>
        /// Set the width of the mod list with the details open. While they are collapsed,
        /// SplitContainer leaves the splitter's width out of the details' fixed width,
        /// and the list comes back narrower by that much at the next resize.
        /// </summary>
        private void SetListWidth(int width)
        {
            var collapsed = splitContainer1.Panel2Collapsed;
            splitContainer1.Panel2Collapsed  = false;
            splitContainer1.SplitterDistance = width;
            splitContainer1.Panel2Collapsed  = collapsed;
        }

        private void SetDetailsShown(bool shown)
        {
            if (splitContainer1.Panel2Collapsed == shown)
            {
                splitContainer1.Panel2Collapsed = !shown;
            }
        }

        private void ShowQueue()
        {
            queueOpened = true;
            UpdateSidePanels();
            queuePanel?.FocusFirst();
        }

        private void HideQueue()
        {
            var hadFocus = queuePanel?.ContainsFocus ?? false;
            queueOpened = false;
            UpdateSidePanels();
            if (hadFocus)
            {
                FocusListOrPage();
            }
        }

        private void ApplyQueue()
        {
            var changes = ManageMods.PendingChangeSet;
            if (!Wait.Busy && changes.Count > 0 && !ManageMods.HasConflicts)
            {
                Changeset_OnConfirmChanges(changes);
            }
        }

        private void QueuePanel_Undo(ModChange change)
        {
            // Keeping a mod that would be removed lasts, so ask first
            if (!change.IsAutoRemoval
                || new ChangesetRow(change, new List<ModuleLabel>(), null).ConfirmUncheck())
            {
                ManageMods.RemoveChangesetItem(change);
            }
        }

        /// <summary>
        /// Before the window closes, so the saved width of the list is the one without the queue
        /// </summary>
        private void RemoveQueueForClosing()
        {
            queueReady = false;
            if (queuePanel != null && queueStrip != null)
            {
                queuePanel.Visible = false;
                queueStrip.Visible = false;
                PerformLayout();
                splitContainer1.Panel2Collapsed = false;
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateSidePanels();
        }

        #if NET5_0_OR_GREATER
        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            UpdateSidePanels();
        }
        #endif

        private QueuePanel? queuePanel;
        private QueueStrip? queueStrip;
        private QueueModel? queueModel;
        private bool        queueReady;
        private bool        queueOpened;
        private bool        wantDetails;
        private bool        updatingSidePanels;
        private int         detailsWidth;
    }
}
