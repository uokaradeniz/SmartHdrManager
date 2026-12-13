using System;

namespace SmartHdrManager
{
    /// <summary>
    /// Decides whether the saved Night Light state may be restored. Kept free of Windows dependencies
    /// so the schedule/ownership rules can be tested directly.
    /// </summary>
    internal static class NightLightPolicy
    {
        // Windows Settings and the app can map the same slider percentage to slightly different
        // kelvin values. Treat values within this distance as the temporary strength we wrote.
        private const int TemperatureToleranceKelvin = 150;

        /// <summary>
        /// True when restoring would overwrite a newer state: the value is already back to the saved
        /// state, changed by the user/program, or changed by the Night Light schedule after the app's
        /// own write.
        /// </summary>
        internal static bool ShouldSkipRestore(NightLightState current, NightLightState original,
                                               bool expectedCurrentEnabled, ulong appliedModified,
                                               out string message)
        {
            if (current.Enabled == original.Enabled)
            {
                message = string.Empty;
                return true;
            }

            if (current.Enabled != expectedCurrentEnabled)
            {
                message = "Night light was changed by you or its schedule – left as it is.";
                return true;
            }

            // The schedule can write the same on/off state again (for example at sunrise while Night
            // Light is already off). The newer timestamp and the scheduled cause mean the schedule has
            // taken over; restoring the pre-HDR state would contradict it.
            if (current.TransitionCause == NightLightTransitionCause.Scheduled &&
                current.ModifiedUnixSeconds > appliedModified)
            {
                message = "Night light was changed by its schedule while HDR was on – left as it is.";
                return true;
            }

            message = string.Empty;
            return false;
        }

        /// <summary>
        /// Decides how to restore the Night Light settings. A newer write can come from Windows updating
        /// only the schedule/sunset fields; in that case the strength can still be restored without
        /// overwriting the newer schedule. Only a newer color temperature means the user changed the
        /// strength and should win.
        /// </summary>
        internal static SettingsRestoreAction DecideSettingsRestore(
            NightLightSettings current, NightLightSettings original, ulong appliedModified,
            int appliedColorTemperature, out string message)
        {
            if (current.ModifiedUnixSeconds <= appliedModified)
            {
                message = string.Empty;
                return SettingsRestoreAction.Full;
            }

            if (Math.Abs(current.EffectiveColorTemperature - appliedColorTemperature) > TemperatureToleranceKelvin)
            {
                int currentPercent = NightLightStrength.PercentFromKelvin(current.EffectiveColorTemperature);
                int appliedPercent = NightLightStrength.PercentFromKelvin(appliedColorTemperature);
                message = $"Night light strength was changed while HDR was on ({currentPercent} % instead of the temporary {appliedPercent} %) – left as it is.";
                return SettingsRestoreAction.Skip;
            }

            if (Math.Abs(current.EffectiveColorTemperature - original.EffectiveColorTemperature) <= TemperatureToleranceKelvin &&
                !current.Previewing)
            {
                message = string.Empty;
                return SettingsRestoreAction.Skip;
            }

            message = string.Empty;
            return SettingsRestoreAction.TemperatureOnly;
        }
    }

    internal enum SettingsRestoreAction
    {
        Full,
        TemperatureOnly,
        Skip
    }
}
