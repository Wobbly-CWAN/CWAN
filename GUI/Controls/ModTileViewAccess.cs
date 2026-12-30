using System.Drawing;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: the tiles for a screen reader. The view is one painted control, so each tile is
    /// a child object of its accessibility object (MSAA). Mono has no bridge to a screen reader.
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    internal partial class ModTileView
    {
        protected override AccessibleObject CreateAccessibilityInstance() => new ListAccess(this);

        // One per item, made when asked for
        private TileAccess?[] tileAccess = new TileAccess?[0];
        private string lastSaid = "";

        private TileAccess? AccessAt(int i)
        {
            if (i < 0 || i >= items.Count)
            {
                return null;
            }
            if (tileAccess.Length != items.Count)
            {
                tileAccess = new TileAccess?[items.Count];
            }
            return tileAccess[i] ??= new TileAccess(this, i, items[i].Identifier);
        }

        private string NameOf(GUIMod mod)
            => InfoSource?.Invoke(mod)?.AccessibleName ?? mod.Name;

        private void Say(AccessibleEvents what, int child)
        {
            if (IsHandleCreated)
            {
                // WinForms adds 1 to the child's number, so -1 is the control itself
                AccessibilityNotifyClients(what, child);
            }
        }

        private void SayCurrent()
        {
            if (current >= 0 && current < items.Count)
            {
                lastSaid = NameOf(items[current]);
                if (Focused)
                {
                    Say(AccessibleEvents.Focus, current);
                }
                Say(AccessibleEvents.Selection, current);
            }
        }

        /// <summary>What the tiles say may have changed, such as after a press</summary>
        internal void InfoChanged()
        {
            Invalidate();
            if (current >= 0 && current < items.Count)
            {
                var name = NameOf(items[current]);
                if (name != lastSaid)
                {
                    lastSaid = name;
                    Say(AccessibleEvents.NameChange, current);
                }
            }
        }

        private class ListAccess : ControlAccessibleObject
        {
            public ListAccess(ModTileView view)
                : base(view)
            {
                this.view = view;
            }

            public override string? Description
                => view.items.Count == 0 ? Properties.Resources.ModTilesEmpty : base.Description;

            public override int GetChildCount() => view.items.Count;

            public override AccessibleObject? GetChild(int index) => view.AccessAt(index);

            public override AccessibleObject? GetFocused()
                => view.Focused ? view.AccessAt(view.current) ?? (AccessibleObject)this
                                : null;

            public override AccessibleObject? GetSelected() => view.AccessAt(view.current);

            public override AccessibleObject? HitTest(int x, int y)
            {
                var client = view.PointToClient(new Point(x, y));
                var index  = view.HitTest(client).Index;
                return index >= 0                          ? view.AccessAt(index)
                       : view.ClientRectangle.Contains(client) ? this
                                                               : null;
            }

            private readonly ModTileView view;
        }

        private class TileAccess : AccessibleObject
        {
            public TileAccess(ModTileView view, int index, string identifier)
            {
                this.view       = view;
                this.index      = index;
                this.identifier = identifier;
            }

            /// <summary>Is this mod still at this place? A reader may keep us after a new list.</summary>
            private bool Valid => index < view.items.Count
                                  && view.items[index].Identifier == identifier;

            public override AccessibleObject? Parent => view.AccessibilityObject;

            public override AccessibleRole Role => AccessibleRole.ListItem;

            public override string? Name => Valid ? view.NameOf(view.items[index]) : null;

            public override string? Description => Valid ? view.items[index].Abstract : null;

            public override Rectangle Bounds
                => Valid && view.IsHandleCreated
                       ? view.RectangleToScreen(view.PartBounds(index, TilePart.Tile))
                       : Rectangle.Empty;

            public override AccessibleStates State
            {
                get
                {
                    if (!Valid)
                    {
                        return AccessibleStates.Unavailable;
                    }
                    var state = AccessibleStates.Focusable | AccessibleStates.Selectable;
                    if (index == view.current)
                    {
                        state |= AccessibleStates.Selected;
                        if (view.Focused)
                        {
                            state |= AccessibleStates.Focused;
                        }
                    }
                    if (!view.PartBounds(index, TilePart.Tile).IntersectsWith(view.ClientRectangle))
                    {
                        state |= AccessibleStates.Offscreen;
                    }
                    return state;
                }
            }

            /// <summary>What Space does, and Details where Space does nothing. Never Remove.</summary>
            private TileButton MainButton(TileInfo? info)
                => info?.Left is TileButton.Install or TileButton.Update or TileButton.Undo
                       ? info.Left
                       : TileButton.Details;

            public override string? DefaultAction
                => Valid ? ButtonText(MainButton(view.InfoSource?.Invoke(view.items[index])))
                         : null;

            public override void DoDefaultAction()
            {
                if (Valid && view.IsHandleCreated)
                {
                    // Later, as a press may open a question, and the reader would wait for it
                    view.BeginInvoke((MethodInvoker)Press);
                }
            }

            private void Press()
            {
                // Like a real button, a hidden or switched off list takes no press
                if (Valid && view.CanSelect)
                {
                    var mod    = view.items[index];
                    var button = MainButton(view.InfoSource?.Invoke(mod));
                    view.MoveTo(index, true);
                    if (!view.Repeated(mod, TilePart.Left))
                    {
                        view.ButtonClicked?.Invoke(mod, button);
                    }
                }
            }

            public override void Select(AccessibleSelection flags)
            {
                if (!Valid)
                {
                    return;
                }
                if ((flags & AccessibleSelection.TakeFocus) != 0)
                {
                    view.Focus();
                }
                if ((flags & (AccessibleSelection.TakeFocus | AccessibleSelection.TakeSelection)) != 0)
                {
                    view.MoveTo(index, true);
                }
            }

            public override AccessibleObject? Navigate(AccessibleNavigation direction)
                => direction switch
                {
                    AccessibleNavigation.Next     => view.AccessAt(index + 1),
                    AccessibleNavigation.Previous => view.AccessAt(index - 1),
                    _                             => base.Navigate(direction),
                };

            private readonly ModTileView view;
            private readonly int         index;
            private readonly string      identifier;
        }
    }
}
