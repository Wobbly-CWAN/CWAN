namespace CKAN.GUI
{
    partial class ManageGameInstancesDialog
    {
        /// <summary>
        /// Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        /// Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        /// <summary>
        /// Required method for Designer support - do not modify
        /// the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            this.components = new System.ComponentModel.Container();
            System.ComponentModel.ComponentResourceManager resources = new SingleAssemblyComponentResourceManager(typeof(ManageGameInstancesDialog));
            System.Windows.Forms.ListViewItem listViewItem1 = new System.Windows.Forms.ListViewItem(new string[] {
            "dsadsa",
            "",
            ""}, -1);
            this.GameInstancesListView = new ThemedListView();
            this.GameInstallName = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.GameInstallType = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.Game = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.GameInstallVersion = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.GamePlayTime = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.GameInstallPath = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.GameInstallStatus = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.HeaderLabel = new System.Windows.Forms.Label();
            this.AddSourceMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            this.UpgradeMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            this.RollbackMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            this.SelectButton = new System.Windows.Forms.Button();
            this.AddNewButton = new CKAN.GUI.DropdownMenuButton();
            this.AddNewMenu = new System.Windows.Forms.ContextMenuStrip(this.components);
            this.InstanceListContextMenuStrip = new System.Windows.Forms.ContextMenuStrip(this.components);
            this.openDirectoryMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            this.AddToCKANMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            this.ImportFromSteamMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            this.CloneGameInstanceMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            this.RenameButton = new System.Windows.Forms.Button();
            this.SetAsDefaultCheckbox = new System.Windows.Forms.CheckBox();
            this.ForgetButton = new System.Windows.Forms.Button();
            this.CreateButton = new System.Windows.Forms.Button();
            this.AddSeparator = new System.Windows.Forms.ToolStripSeparator();
            this.AddNewMenu.SuspendLayout();
            this.SuspendLayout();
            //
            // GameInstancesListView
            //
            this.GameInstancesListView.Anchor = ((System.Windows.Forms.AnchorStyles)((((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom)
            | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.GameInstancesListView.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this.GameInstancesListView.Columns.AddRange(new System.Windows.Forms.ColumnHeader[] {
            this.GameInstallName,
            this.GameInstallType,
            this.Game,
            this.GameInstallVersion,
            this.GameInstallStatus,
            this.GamePlayTime,
            this.GameInstallPath});
            this.GameInstancesListView.FullRowSelect = true;
            this.GameInstancesListView.HideSelection = false;
            this.GameInstancesListView.Items.AddRange(new System.Windows.Forms.ListViewItem[] {
            listViewItem1});
            this.GameInstancesListView.Location = new System.Drawing.Point(12, 48);
            this.GameInstancesListView.MultiSelect = false;
            this.GameInstancesListView.Name = "GameInstancesListView";
            this.GameInstancesListView.Size = new System.Drawing.Size(736, 291);
            this.GameInstancesListView.TabIndex = 0;
            this.GameInstancesListView.UseCompatibleStateImageBehavior = false;
            this.GameInstancesListView.View = System.Windows.Forms.View.Details;
            this.GameInstancesListView.SelectedIndexChanged += new System.EventHandler(this.GameInstancesListView_SelectedIndexChanged);
            this.GameInstancesListView.DoubleClick += new System.EventHandler(this.GameInstancesListView_DoubleClick);
            this.GameInstancesListView.MouseClick += new System.Windows.Forms.MouseEventHandler(this.GameInstancesListView_Click);
            this.GameInstancesListView.KeyDown += new System.Windows.Forms.KeyEventHandler(this.GameInstancesListView_KeyDown);
            //
            // InstanceListContextMenuStrip
            //
            this.InstanceListContextMenuStrip.Items.AddRange(new System.Windows.Forms.ToolStripItem[] {
            this.openDirectoryMenuItem,
            this.UpgradeMenuItem,
            this.RollbackMenuItem});
            this.InstanceListContextMenuStrip.Name = "InstanceListContextMenuStrip";
            this.InstanceListContextMenuStrip.Size = new System.Drawing.Size(180, 30);
            //
            // openDirectoryToolStripMenuItem
            //
            this.openDirectoryMenuItem.Name = "openDirectoryMenuItem";
            this.openDirectoryMenuItem.Size = new System.Drawing.Size(180, 30);
            this.openDirectoryMenuItem.Click += new System.EventHandler(this.OpenDirectoryMenuItem_Click);
            resources.ApplyResources(this.openDirectoryMenuItem, "openDirectoryMenuItem");
            //
            // UpgradeMenuItem
            //
            this.UpgradeMenuItem.Name = "UpgradeMenuItem";
            this.UpgradeMenuItem.Size = new System.Drawing.Size(180, 30);
            this.UpgradeMenuItem.Click += new System.EventHandler(this.UpgradeMenuItem_Click);
            //
            // RollbackMenuItem
            //
            this.RollbackMenuItem.Name = "RollbackMenuItem";
            this.RollbackMenuItem.Size = new System.Drawing.Size(180, 30);
            this.RollbackMenuItem.Click += new System.EventHandler(this.RollbackMenuItem_Click);
            //
            // HeaderLabel
            //
            this.HeaderLabel.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.HeaderLabel.AutoEllipsis = true;
            this.HeaderLabel.Location = new System.Drawing.Point(12, 10);
            this.HeaderLabel.Name = "HeaderLabel";
            this.HeaderLabel.Size = new System.Drawing.Size(464, 28);
            //
            // GameInstallStatus
            //
            this.GameInstallStatus.Width = 150;
            //
            // GameInstallName
            //
            this.GameInstallName.Width = 130;
            resources.ApplyResources(this.GameInstallName, "GameInstallName");
            //
            // GameInstallType
            //
            this.GameInstallType.Width = 105;
            //
            // Game
            //
            this.Game.Width = 70;
            resources.ApplyResources(this.Game, "Game");
            //
            // GameInstallVersion
            //
            this.GameInstallVersion.Width = 70;
            resources.ApplyResources(this.GameInstallVersion, "GameInstallVersion");
            //
            // GamePlayTime
            //
            this.GamePlayTime.Width = 120;
            this.GamePlayTime.TextAlign = System.Windows.Forms.HorizontalAlignment.Right;
            resources.ApplyResources(this.GamePlayTime, "GamePlayTime");
            //
            // GameInstallPath
            //
            this.GameInstallPath.Width = 370;
            resources.ApplyResources(this.GameInstallPath, "GameInstallPath");
            //
            // SetAsDefaultCheckbox
            //
            this.SetAsDefaultCheckbox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
            this.SetAsDefaultCheckbox.AutoSize = true;
            this.SetAsDefaultCheckbox.AutoCheck = false;
            this.SetAsDefaultCheckbox.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.SetAsDefaultCheckbox.Location = new System.Drawing.Point(12, 349);
            this.SetAsDefaultCheckbox.Name = "SetAsDefaultCheckbox";
            this.SetAsDefaultCheckbox.Size = new System.Drawing.Size(91, 17);
            this.SetAsDefaultCheckbox.TabIndex = 6;
            this.SetAsDefaultCheckbox.UseVisualStyleBackColor = true;
            this.SetAsDefaultCheckbox.Click += new System.EventHandler(this.SetAsDefaultCheckbox_Click);
            resources.ApplyResources(this.SetAsDefaultCheckbox, "SetAsDefaultCheckbox");
            //
            // ForgetButton
            //
            this.ForgetButton.AutoSize = true;
            this.ForgetButton.AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowOnly;
            this.ForgetButton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right)));
            this.ForgetButton.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.ForgetButton.Location = new System.Drawing.Point(270, 345);
            this.ForgetButton.Name = "ForgetButton";
            this.ForgetButton.Size = new System.Drawing.Size(80, 23);
            this.ForgetButton.TabIndex = 5;
            this.ForgetButton.UseVisualStyleBackColor = true;
            this.ForgetButton.Click += new System.EventHandler(this.Forget_Click);
            resources.ApplyResources(this.ForgetButton, "ForgetButton");
            //
            // RenameButton
            //
            this.RenameButton.AutoSize = true;
            this.RenameButton.AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowOnly;
            this.RenameButton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right)));
            this.RenameButton.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.RenameButton.Location = new System.Drawing.Point(356, 345);
            this.RenameButton.Name = "RenameButton";
            this.RenameButton.Size = new System.Drawing.Size(80, 23);
            this.RenameButton.TabIndex = 4;
            this.RenameButton.UseVisualStyleBackColor = true;
            this.RenameButton.Click += new System.EventHandler(this.RenameButton_Click);
            resources.ApplyResources(this.RenameButton, "RenameButton");
            //
            // AddNewButton
            //
            this.AddNewButton.AutoSize = true;
            this.AddNewButton.AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowOnly;
            this.AddNewButton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.AddNewButton.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.AddNewButton.Location = new System.Drawing.Point(658, 10);
            this.AddNewButton.Padding = new System.Windows.Forms.Padding(0);
            this.AddNewButton.Menu = this.AddNewMenu;
            this.AddNewButton.Name = "AddNewButton";
            this.AddNewButton.Size = new System.Drawing.Size(90, 23);
            this.AddNewButton.TabIndex = 3;
            this.AddNewButton.UseVisualStyleBackColor = true;
            resources.ApplyResources(this.AddNewButton, "AddNewButton");
            //
            // AddNewMenu
            //
            this.AddNewMenu.Items.AddRange(new System.Windows.Forms.ToolStripItem[] {
            this.AddToCKANMenuItem,
            this.CloneGameInstanceMenuItem,
            this.AddSeparator,
            this.AddSourceMenuItem,
            this.ImportFromSteamMenuItem});
            this.AddNewMenu.Name = "AddNewMenu";
            this.AddNewMenu.Size = new System.Drawing.Size(222, 48);
            //
            // AddSourceMenuItem
            //
            this.AddSourceMenuItem.Name = "AddSourceMenuItem";
            this.AddSourceMenuItem.Size = new System.Drawing.Size(216, 22);
            this.AddSourceMenuItem.Click += new System.EventHandler(this.AddSourceMenuItem_Click);
            //
            // AddToCKANMenuItem
            //
            this.AddToCKANMenuItem.Name = "AddToCKANMenuItem";
            this.AddToCKANMenuItem.Size = new System.Drawing.Size(216, 22);
            this.AddToCKANMenuItem.Click += new System.EventHandler(this.AddToCKANMenuItem_Click);
            resources.ApplyResources(this.AddToCKANMenuItem, "AddToCKANMenuItem");
            //
            // ImportFromSteamMenuItem
            //
            this.ImportFromSteamMenuItem.Name = "ImportFromSteamMenuItem";
            this.ImportFromSteamMenuItem.Size = new System.Drawing.Size(216, 22);
            this.ImportFromSteamMenuItem.Click += new System.EventHandler(this.ImportFromSteamMenuItem_Click);
            resources.ApplyResources(this.ImportFromSteamMenuItem, "ImportFromSteamMenuItem");
            //
            // CloneGameInstanceMenuItem
            //
            this.CloneGameInstanceMenuItem.Name = "CloneGameInstanceMenuItem";
            this.CloneGameInstanceMenuItem.Size = new System.Drawing.Size(216, 22);
            this.CloneGameInstanceMenuItem.Click += new System.EventHandler(this.CloneGameInstanceMenuItem_Click);
            resources.ApplyResources(this.CloneGameInstanceMenuItem, "CloneGameInstanceMenuItem");
            //
            // SelectButton
            //
            this.SelectButton.AutoSize = true;
            this.SelectButton.AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowOnly;
            this.SelectButton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right)));
            this.SelectButton.Enabled = false;
            this.SelectButton.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.SelectButton.Location = new System.Drawing.Point(608, 345);
            this.SelectButton.Name = "SelectButton";
            this.SelectButton.Size = new System.Drawing.Size(140, 23);
            this.SelectButton.TabIndex = 1;
            this.SelectButton.UseVisualStyleBackColor = true;
            this.SelectButton.Click += new System.EventHandler(this.SelectButton_Click);
            resources.ApplyResources(this.SelectButton, "SelectButton");
            //
            // AddSeparator
            //
            this.AddSeparator.Name = "AddSeparator";
            this.AddSeparator.Size = new System.Drawing.Size(213, 6);
            //
            // CreateButton
            //
            this.CreateButton.AutoSize = true;
            this.CreateButton.AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowOnly;
            this.CreateButton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.CreateButton.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.CreateButton.Location = new System.Drawing.Point(482, 10);
            this.CreateButton.Name = "CreateButton";
            this.CreateButton.Size = new System.Drawing.Size(170, 23);
            this.CreateButton.TabIndex = 2;
            this.CreateButton.UseVisualStyleBackColor = true;
            this.CreateButton.Click += new System.EventHandler(this.CreateButton_Click);
            //
            // ManageGameInstancesDialog
            //
            this.AcceptButton = this.SelectButton;
            this.AutoScaleDimensions = new System.Drawing.SizeF(96F, 96F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Dpi;
            this.ClientSize = new System.Drawing.Size(760, 380);
            this.Controls.Add(this.ForgetButton);
            this.Controls.Add(this.SetAsDefaultCheckbox);
            this.Controls.Add(this.RenameButton);
            this.Controls.Add(this.AddNewButton);
            this.Controls.Add(this.CreateButton);
            this.Controls.Add(this.SelectButton);
            this.Controls.Add(this.GameInstancesListView);
            this.Controls.Add(this.HeaderLabel);
            this.MinimizeBox = false;
            this.MaximizeBox = false;
            this.HelpButton = true;
            this.Icon = EmbeddedImages.AppIcon;
            this.MinimumSize = new System.Drawing.Size(654, 240);
            this.Name = "ManageGameInstancesDialog";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            resources.ApplyResources(this, "$this");
            this.InstanceListContextMenuStrip.ResumeLayout(false);
            this.AddNewMenu.ResumeLayout(false);
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion

        private CKAN.GUI.ThemedListView GameInstancesListView;
        private System.Windows.Forms.ColumnHeader GameInstallName;
        private System.Windows.Forms.ColumnHeader GameInstallType;
        private System.Windows.Forms.ColumnHeader Game;
        private System.Windows.Forms.ColumnHeader GameInstallVersion;
        private System.Windows.Forms.ColumnHeader GamePlayTime;
        private System.Windows.Forms.ColumnHeader GameInstallPath;
        private System.Windows.Forms.ColumnHeader GameInstallStatus;
        private System.Windows.Forms.Label HeaderLabel;
        private System.Windows.Forms.ToolStripMenuItem AddSourceMenuItem;
        private System.Windows.Forms.ToolStripMenuItem UpgradeMenuItem;
        private System.Windows.Forms.ToolStripMenuItem RollbackMenuItem;
        private System.Windows.Forms.Button SelectButton;
        private CKAN.GUI.DropdownMenuButton AddNewButton;
        private System.Windows.Forms.ContextMenuStrip AddNewMenu;
        private System.Windows.Forms.ContextMenuStrip InstanceListContextMenuStrip;
        private System.Windows.Forms.ToolStripMenuItem openDirectoryMenuItem;
        private System.Windows.Forms.ToolStripMenuItem AddToCKANMenuItem;
        private System.Windows.Forms.ToolStripMenuItem ImportFromSteamMenuItem;
        private System.Windows.Forms.ToolStripMenuItem CloneGameInstanceMenuItem;
        private System.Windows.Forms.Button RenameButton;
        private System.Windows.Forms.CheckBox SetAsDefaultCheckbox;
        private System.Windows.Forms.Button ForgetButton;
        private System.Windows.Forms.Button CreateButton;
        private System.Windows.Forms.ToolStripSeparator AddSeparator;
    }
}
