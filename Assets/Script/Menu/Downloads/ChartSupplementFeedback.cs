using YARG.Downloads;
using YARG.Localization;
using YARG.Menu.Persistent;
using YARG.Menu.QolKit;
using YARG.Settings;

namespace YARG.Menu.Downloads
{
    /// <summary>
    /// What the player sees of a supplement run (<see cref="SupplementJob"/>): its state, its one-line report and the
    /// toast at its end; and the generator from the settings.
    /// </summary>
    public static class ChartSupplementFeedback
    {
        private const string KEY = "Menu.Downloads.Supplement.";

        /// <summary>The configured generator folder and its Python (either null when missing).</summary>
        public static (string Python, string Generator) Locate()
        {
            var settings = SettingsManager.Settings;
            string generator = ChartSupplementer.FindGenerator(settings.SupplementGeneratorPath);
            return (ChartSupplementer.FindPython(settings.SupplementPythonPath, generator), generator);
        }

        public static bool IsSetUp
        {
            get
            {
                var (python, generator) = Locate();
                return python != null && generator != null;
            }
        }

        /// <summary>"Supplemented", "Supplementing 40%"... for the queue panel and the details panel.</summary>
        public static string StateText(SupplementJob job)
        {
            return job.State switch
            {
                SupplementState.Queued  => Localize.Key(KEY + "Queued"),
                SupplementState.Running => Localize.KeyFormat(KEY + "Running", Localize.Percent(job.Progress)),
                SupplementState.Done when job.Outcome is { Written: true } =>
                    QolColors.Tint(Localize.Key(KEY + "Done"), QolColors.Positive),
                SupplementState.Done    => QolColors.Tint(Localize.Key(KEY + "Nothing"), QolColors.Highlight),
                SupplementState.Failed  => QolColors.Tint(Localize.Key(KEY + "Failed"), QolColors.Negative),
                _                       => Localize.Key("Menu.Downloads.Cancelled"),
            };
        }

        /// <summary>The run's one-line report (parts added and skipped), or its error.</summary>
        public static string Detail(SupplementJob job)
        {
            if (job.State == SupplementState.Running) return job.Status ?? string.Empty;
            if (job.Outcome != null) return ChartSupplementer.Summary(job.Outcome);
            return job.Error ?? string.Empty;
        }

        /// <summary>Reports a finished run.</summary>
        public static void Toast(SupplementJob job)
        {
            string title = "<noparse>" + job.Title + "</noparse>";
            string detail = "<noparse>" + Detail(job) + "</noparse>";
            switch (job.State)
            {
                case SupplementState.Done when job.Outcome is { Written: true }:
                    ToastManager.ToastSuccess(Localize.KeyFormat(KEY + "Toast", title, detail));
                    break;
                case SupplementState.Done:
                    ToastManager.ToastInformation(Localize.KeyFormat(KEY + "NothingToast", title, detail));
                    break;
                case SupplementState.Failed:
                    ToastManager.ToastError(Localize.KeyFormat(KEY + "FailedToast", title, detail));
                    break;
            }
        }
    }
}
