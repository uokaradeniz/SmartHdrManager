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
        /// True when restoring would overwrite a newer state: the value is already at the restore
        /// target, changed by the user/program, or changed by the Night Light schedule after the app's
        /// own write.
        /// </summary>
        internal static bool ShouldSkipRestore(NightLightState current,
                                               bool expectedCurrentEnabled, bool targetEnabled,
                                               ulong appliedModified, out string message)
        {
            if (current.Enabled == targetEnabled)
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
        /// Returns the schedule window that applies at <paramref name="nowLocal"/>: whether the
        /// schedule is enabled, whether Night Light should be on, and the latest transition time.
        /// The schedule is read from the same settings value that Windows Settings writes.
        /// </summary>
        internal static (bool Enabled, bool ExpectedOn, DateTime LatestTransitionLocal) EvaluateSchedule(
            NightLightSettings? settings, DateTime nowLocal)
        {
            if (settings == null || !settings.ScheduleEnabled)
                return (false, false, DateTime.MinValue);

            byte onHour;
            byte onMinute;
            byte offHour;
            byte offMinute;

            if (settings.OnSunSchedule)
            {
                onHour = settings.Sunset?.Hour ?? 0;
                onMinute = settings.Sunset?.Minute ?? 0;
                offHour = settings.Sunrise?.Hour ?? 0;
                offMinute = settings.Sunrise?.Minute ?? 0;
            }
            else
            {
                (byte Hour, byte Minute) start = settings.ScheduledStart();
                (byte Hour, byte Minute) end = settings.ScheduledEnd();
                onHour = start.Hour;
                onMinute = start.Minute;
                offHour = end.Hour;
                offMinute = end.Minute;
            }

            TimeSpan onTime = new TimeSpan(onHour, onMinute, 0);
            TimeSpan offTime = new TimeSpan(offHour, offMinute, 0);
            if (onTime == offTime)
                return (false, false, DateTime.MinValue);

            DateTime todayOn = nowLocal.Date + onTime;
            DateTime todayOff = nowLocal.Date + offTime;
            DateTime lastOn = todayOn <= nowLocal ? todayOn : todayOn.AddDays(-1);
            DateTime lastOff = todayOff <= nowLocal ? todayOff : todayOff.AddDays(-1);

            if (lastOn >= lastOff)
                return (true, true, lastOn);

            return (true, false, lastOff);
        }

        /// <summary>
        /// Chooses the on/off state to restore when HDR ends. Normally this is the state that was
        /// saved before HDR started. If a scheduled Night Light transition happened while HDR was
        /// on, the schedule has taken over and its expected state wins instead.
        /// </summary>
        internal static bool ResolveRestoreTarget(bool originalEnabled, DateTime holdStartedAtLocal,
                                                  NightLightSettings? settings, DateTime nowLocal)
        {
            if (settings == null)
                return originalEnabled;

            (bool Enabled, bool ExpectedOn, DateTime LatestTransitionLocal) window =
                EvaluateSchedule(settings, nowLocal);

            if (!window.Enabled)
                return originalEnabled;

            if (window.LatestTransitionLocal > holdStartedAtLocal)
                return window.ExpectedOn;

            return originalEnabled;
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
