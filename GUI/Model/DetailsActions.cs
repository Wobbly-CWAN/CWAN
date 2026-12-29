using System;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork: the kinds of thing the details page offers for a mod
    /// </summary>
    public enum DetailsActionKind { None, Install, Remove, UpdateAndRemove, Queued, ComesAlong }

    /// <summary>CWAN fork: what the details page offers for a mod</summary>
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    public sealed class DetailsActions
    {
        private DetailsActions(DetailsActionKind kind,
                               string            status,
                               string            updateText,
                               bool              conflict,
                               ModChange?        undo)
        {
            Kind       = kind;
            Status     = status;
            UpdateText = updateText;
            Conflict   = conflict;
            Undo       = undo;
        }

        public DetailsActionKind Kind       { get; }
        /// <summary>"" when there is none</summary>
        public string            Status     { get; }
        /// <summary>Text of the Update button</summary>
        public string            UpdateText { get; }
        public bool              Conflict   { get; }
        public ModChange?        Undo       { get; }

        public static DetailsActions For(bool      installed,
                                         bool      hasBox,
                                         bool      hasUpdateButton,
                                         string    latestVersion,
                                         QueueRow? queued)
        {
            var update = string.Format(Properties.Resources.ModDetailsUpdate, latestVersion);
            var (kind, status, undo) = queued switch
            {
                { Own: true }  => (DetailsActionKind.Queued,
                                   string.Format(Properties.Resources.ModDetailsQueued, queued.Action),
                                   queued.UndoChange),
                not null       => (DetailsActionKind.ComesAlong,
                                   Properties.Resources.ModDetailsComesAlong,
                                   null),
                _              => (!hasBox           ? DetailsActionKind.None
                                   : !installed      ? DetailsActionKind.Install
                                   : hasUpdateButton ? DetailsActionKind.UpdateAndRemove
                                                     : DetailsActionKind.Remove,
                                   "",
                                   (ModChange?)null),
            };
            return new DetailsActions(kind, status, update, queued?.Conflict != null, undo);
        }
    }
}
