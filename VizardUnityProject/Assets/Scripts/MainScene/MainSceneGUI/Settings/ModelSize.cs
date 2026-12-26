// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

using System.Globalization;

/// <summary>Only the UI uses factors. Preferences, messages and rendering use absolute scales.</summary>
internal static class ModelSize
{
    // These references are part of the Basilisk vizSizeFactors.swg conversion contract.
    internal const float SpacecraftPlanet = 5f;
    internal const float SpacecraftHelio = 5f;
    internal const float CelestialBodyHelio = 10f;

    internal static float Resolve(double scale, float fallback)
    {
        float value = (float)scale;
        return value > 0 && float.IsFinite(value) ? value : fallback;
    }

    internal static string FactorText(float scale, float factory)
    {
        string text = ((double)scale / factory).ToString("G7", CultureInfo.InvariantCulture);
        return text.Contains(".") || text.Contains("E") ? text : text + ".0";
    }

    internal static bool TryParseFactor(string text, float factory, out float scale)
    {
        // Accept the decimal point shown by the panel and the user's local decimal separator.
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double factor))
            double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out factor);
        scale = Resolve(factor * factory, 0);
        return scale > 0;
    }
}
