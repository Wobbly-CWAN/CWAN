using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: the order Tab goes through a window's controls. Mono can't walk it
    /// backwards, as it enters a nested container at its first control then.
    /// </summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    internal static class TabOrder
    {
        public static IEnumerable<Control> Stops(Control root)
            => root.Controls.Cast<Control>()
                            .Where(c => c.Visible && c.Enabled)
                            .OrderBy(c => c.TabIndex)
                            .SelectMany(c =>
                            {
                                var inner = Stops(c).ToArray();
                                // A container passes the focus on to what's in it
                                return c.TabStop && c.CanSelect
                                       && !(c is ContainerControl && inner.Length > 0)
                                           ? inner.Prepend(c)
                                           : inner;
                            });

        /// <summary>The stop before or after the focused one, or null if none is focused</summary>
        public static Control? Neighbour(Control root, bool forward)
        {
            var stops = Stops(root).ToList();
            var at    = stops.FindIndex(c => c.Focused);
            return at < 0 ? null
                          : stops[(at + (forward ? 1 : stops.Count - 1)) % stops.Count];
        }
    }
}
