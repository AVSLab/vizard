/*
 ISC License

 Copyright (c) 2025, Autonomous Vehicle Systems Lab, University of Colorado at Boulder

 Permission to use, copy, modify, and/or distribute this software for any
 purpose with or without fee is hereby granted, provided that the above
 copyright notice and this permission notice appear in all copies.

 THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES
 WITH REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF
 MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR
 ANY SPECIAL, DIRECT, INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES
 WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN AN
 ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF
 OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THIS SOFTWARE.

 */
using VizProtobufferMessage;
using VizSettings = VizProtobufferMessage.VizMessage.Types.VizSettingsPb;
using System.IO;
using UnityEngine;
/// <summary>
/// Static class that maintains the current persistent user settings, saves them for
/// the next session, loads current scenario's settings and handles resetting the
/// persistent settings to the viz defaults.
/// </summary>
public static class PersistentUserSettings
{
    private const string SolarShadowKey = "Vizard.HeliocentricShadowLimit";
    internal const int DefaultSolarShadowLimit = 10;
    internal static readonly int[] SolarShadowLimits = { 0, 1, 4, 10, 16, 32 };
    private static int userSolarShadowLimit = DefaultSolarShadowLimit;
    private static int? scenarioSolarShadowLimit;

    // Only an explicit user choice should carry over to the next recording.
    internal static int SolarShadowLimit
    {
        get => scenarioSolarShadowLimit ?? userSolarShadowLimit;
        set
        {
            userSolarShadowLimit = value;
            scenarioSolarShadowLimit = null;
        }
    }

    private const string ReflectionKey = "Vizard.SpacecraftReflections";
    internal const SpacecraftReflectionQuality DefaultReflectionQuality = SpacecraftReflectionQuality.Medium;
    private static SpacecraftReflectionQuality userReflectionQuality = DefaultReflectionQuality;
    private static SpacecraftReflectionQuality? scenarioReflectionQuality;

    internal static SpacecraftReflectionQuality ReflectionQuality
    {
        get => scenarioReflectionQuality ?? userReflectionQuality;
        set
        {
            userReflectionQuality = value;
            scenarioReflectionQuality = null;
        }
    }

    private static bool IsValidReflectionQuality(int quality) =>
        quality >= (int)SpacecraftReflectionQuality.Off && quality <= (int)SpacecraftReflectionQuality.High;

    private const string PlanetshineKey = "Vizard.PlanetshineMultiplier";
    internal const float DefaultPlanetshineMultiplier = 1f;
    internal const float MaxPlanetshineMultiplier = 2f;
    private static float userPlanetshineMultiplier = DefaultPlanetshineMultiplier;
    private static float? scenarioPlanetshineMultiplier;

    internal static float PlanetshineMultiplier
    {
        get => scenarioPlanetshineMultiplier ?? userPlanetshineMultiplier;
        set
        {
            userPlanetshineMultiplier = value;
            scenarioPlanetshineMultiplier = null;
        }
    }

    private static bool IsValidPlanetshine(double value) => value >= 0 && value <= MaxPlanetshineMultiplier;

    internal static void ApplyScenarioSpriteSize(VizSettings settings)
    {
        VizardGUISettings.SpacecraftSpriteSize = SpriteSizing.Resolve(
            persistentSettingsFromLastSave?.SpacecraftSpriteSize ?? 0, settings?.SpacecraftSpriteSize ?? 0);
    }

    // Keep a separate marker choice for each tracking point. Comparing B with C is opt-in.
    private const string BodyMarkerKey = "Vizard.ShowCMWhileTrackingB";
    private const string CenterMarkerKey = "Vizard.ShowCMWhileTrackingC";
    internal static (bool body, bool center) MarkerPreferences = (false, true);

    internal static void SelectTrackingPoint(bool center)
    {
        VizardGUISettings.TrackCenterOfMass = center;
        currentSessionUserAppliedSettings.MainCameraTrackingPoint = center ? "C" : "B";
    }

    internal static void SetCenterOfMassVisible(bool visible)
    {
        VizardGUISettings.ShowCenterOfMass = visible;
        if (VizardGUISettings.TrackCenterOfMass) MarkerPreferences.center = visible;
        else MarkerPreferences.body = visible;
    }

    internal static void ApplyScenarioCameraSettings(VizSettings settings)
    {
        // Launch overrides never become user preferences. A later menu choice does.
        VizardGUISettings.TrackCenterOfMass = settings?.MainCameraTrackingPoint switch
        {
            "B" => false,
            "C" => true,
            _ => currentSessionUserAppliedSettings.MainCameraTrackingPoint == "C"
        };
        VizardGUISettings.MarkerVisibility = MarkerPreferences;
        if (settings?.ShowCenterOfMass is -1 or 1)
            VizardGUISettings.ShowCenterOfMass = settings.ShowCenterOfMass == 1;
        scenarioSolarShadowLimit = null;
        scenarioReflectionQuality = null;
        scenarioPlanetshineMultiplier = null;
        if (settings == null) return;

        if (settings.HasHeliocentricShadowLimit &&
            System.Array.IndexOf(SolarShadowLimits, settings.HeliocentricShadowLimit) >= 0)
            scenarioSolarShadowLimit = settings.HeliocentricShadowLimit;

        if (settings.HasSpacecraftReflectionQuality &&
            IsValidReflectionQuality(settings.SpacecraftReflectionQuality))
            scenarioReflectionQuality = (SpacecraftReflectionQuality)settings.SpacecraftReflectionQuality;

        if (settings.HasPlanetshineMultiplier && IsValidPlanetshine(settings.PlanetshineMultiplier))
            scenarioPlanetshineMultiplier = (float)settings.PlanetshineMultiplier;
    }

    private static string persistentSettingsPath = Application.persistentDataPath+"/VizardPersistentSettings.bin";
    public static VizMessage.Types.VizSettingsPb persistentSettingsFromLastSave = new VizMessage.Types.VizSettingsPb()
    {
    };
    
    public static VizMessage.Types.VizSettingsPb currentSessionUserAppliedSettings = new VizMessage.Types.VizSettingsPb()
    {
    };

    private static readonly VizMessage.Types.VizSettingsPb defaultSettings = new VizMessage.Types.VizSettingsPb()
    {
        //General Settings
        Ambient = 0.035,
        SpacecraftShadowBrightness = 0,
        // The viewer and instrument cameras share this light. Keep the existing instrument exposure.
        SunIntensity = 1,
        AttenuateSunLightWithDistance = -1,
        CustomGUIReferenceHeight = 768,
        SpacecraftSizeMultiplier = ModelSize.SpacecraftPlanet,
        SpacecraftHelioViewSizeMultiplier = ModelSize.SpacecraftHelio,
        CelestialBodyHelioViewSizeMultiplier = ModelSize.CelestialBodyHelio,
        //Camera Settings
        KeyboardAngularRate = 2,
        KeyboardZoomRate = 1,
        //Orbit Lines Settings
        OrbitLineSegments = 180,
        RelativeOrbitRange = 360,
        RelativeOrbitFrame = 1,
        SpacecraftOrbitLineWidth = 1,
        CelestialBodyOrbitLineWidth = 1,
        OsculatingOrbitLineRange = { -180, 180 },
        LinesAndFramesLineWidth = 1,
        UseLineRenderersForTargetLinesAndFrames = 1,
        //Ground Track Settings
        OsculatingGroundTrackRange = { -180, 180 },
        //Actuators
        DefaultThrusterColor = { 255,255,255,255 },
        DefaultThrusterPlumeLifeScalar = 1,
        //Sprites
        DefaultSpacecraftSprite = "Circle 255 255 255 255"
    };
    public static void WritePersistentSettings()
    {
        PlayerPrefs.SetInt(BodyMarkerKey, MarkerPreferences.body ? 1 : 0);
        PlayerPrefs.SetInt(CenterMarkerKey, MarkerPreferences.center ? 1 : 0);
        PlayerPrefs.SetInt(SolarShadowKey, userSolarShadowLimit);
        PlayerPrefs.SetInt(ReflectionKey, (int)userReflectionQuality);
        PlayerPrefs.SetFloat(PlanetshineKey, userPlanetshineMultiplier);
        if (!Directory.Exists(Path.GetDirectoryName(persistentSettingsPath)))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(persistentSettingsPath));
        }

        VizMessage messageToWrite = new VizMessage();
        messageToWrite.Settings = currentSessionUserAppliedSettings;
        using (var output = File.Create(persistentSettingsPath))
        {
            Google.Protobuf.MessageExtensions.WriteDelimitedTo(messageToWrite, output);
        }
    }

    public static void ReadPersistentSettings()
    {
        MarkerPreferences = (PlayerPrefs.GetInt(BodyMarkerKey, 0) == 1, PlayerPrefs.GetInt(CenterMarkerKey, 1) == 1);
        int limit = PlayerPrefs.GetInt(SolarShadowKey, DefaultSolarShadowLimit);
        SolarShadowLimit = System.Array.IndexOf(SolarShadowLimits, limit) >= 0 ? limit : DefaultSolarShadowLimit;
        int quality = PlayerPrefs.GetInt(ReflectionKey, (int)DefaultReflectionQuality);
        ReflectionQuality = IsValidReflectionQuality(quality) ? (SpacecraftReflectionQuality)quality : DefaultReflectionQuality;
        float glow = PlayerPrefs.GetFloat(PlanetshineKey, DefaultPlanetshineMultiplier);
        PlanetshineMultiplier = IsValidPlanetshine(glow) ? glow : DefaultPlanetshineMultiplier;
        if (File.Exists(persistentSettingsPath))
        {
            using (FileStream msgFile =
                   File.Open(persistentSettingsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                VizMessage message = VizMessage.Parser.ParseDelimitedFrom(msgFile);
                persistentSettingsFromLastSave = message.Settings;
            }
        }
        else
        {
            persistentSettingsFromLastSave = defaultSettings.Clone();
        }

        currentSessionUserAppliedSettings = persistentSettingsFromLastSave.Clone();
    }

    public static void RestoreVizDefaultSettings()
    { 
        VizardGUISettings.SpacecraftSpriteSize = SpriteSizing.DefaultSize;
        SpriteAppearance.Blinking = true;
        SolarShadowLimit = DefaultSolarShadowLimit;
        ReflectionQuality = DefaultReflectionQuality;
        PlanetshineMultiplier = DefaultPlanetshineMultiplier;
        
        persistentSettingsFromLastSave = defaultSettings.Clone();
        currentSessionUserAppliedSettings = defaultSettings.Clone();
        MarkerPreferences = (false, true);
        ApplyScenarioCameraSettings(null);
        SetOrbitLineSegmentsPer360(persistentSettingsFromLastSave.OrbitLineSegments,false);
    }

    public static void SetOrbitLineSegmentsPer360(int newSegmentCount, bool setByUser)
    {
        persistentSettingsFromLastSave.OrbitLineSegments = newSegmentCount;
        if (setByUser)
        {
            currentSessionUserAppliedSettings.OrbitLineSegments = newSegmentCount;
        }

        foreach(GameObject line in CelestialBodyStateUtilities.CelestialBodyOrbitLines)
        {
            line.GetComponent<OsculatingOrbitLine>().UpdateOrbitLineSegmentCountAndOrbitRange();
        }

        foreach(GameObject line in SpacecraftStateUtilities.SpacecraftOrbitLinesList){
            line.GetComponent<OsculatingOrbitLine>().UpdateOrbitLineSegmentCountAndOrbitRange();
            line.GetComponentInChildren<GroundTrackOsculating>().UpdateOrbitLineSegmentCountAndGroundTrackRange();
        }
    }
    
    public static void SetOsculatingOrbitDegreeRange(int newRangeStart, int newRangeEnd, bool setByUser)
    {
        if (currentSessionUserAppliedSettings.OsculatingOrbitLineRange.Count < 2)
        {
            currentSessionUserAppliedSettings.OsculatingOrbitLineRange.Add(defaultSettings.OsculatingOrbitLineRange[0]);
            currentSessionUserAppliedSettings.OsculatingOrbitLineRange.Add(defaultSettings.OsculatingOrbitLineRange[1]);
        }

        
        if (persistentSettingsFromLastSave.OsculatingOrbitLineRange.Count >= 2)
        {
            persistentSettingsFromLastSave.OsculatingOrbitLineRange[0] = newRangeStart;
            persistentSettingsFromLastSave.OsculatingOrbitLineRange[1] = newRangeEnd;
        }
        else
        {
            persistentSettingsFromLastSave.OsculatingOrbitLineRange.Add(newRangeStart);
            persistentSettingsFromLastSave.OsculatingOrbitLineRange.Add(newRangeEnd);
        }

        if (setByUser)
        {
            //currentUserAppliedSettings.RelativeOrbitRange = newDegreeRange;
            currentSessionUserAppliedSettings.OsculatingOrbitLineRange[0] = newRangeStart;
            currentSessionUserAppliedSettings.OsculatingOrbitLineRange[1] = newRangeEnd;
        }

        foreach(GameObject line in SpacecraftStateUtilities.SpacecraftOrbitLinesList){
            line.GetComponent<OsculatingOrbitLine>().UpdateOrbitLineSegmentCountAndOrbitRange();
        }
    }
    
    public static void SetOsculatingGroundTrackDegreeRange(int newRangeStart, int newRangeEnd, bool setByUser)
    {   

        if (currentSessionUserAppliedSettings.OsculatingGroundTrackRange.Count < 2)
        {
            currentSessionUserAppliedSettings.OsculatingGroundTrackRange.Add(defaultSettings.OsculatingGroundTrackRange[0]);
            currentSessionUserAppliedSettings.OsculatingGroundTrackRange.Add(defaultSettings.OsculatingGroundTrackRange[1]);
        }

        if (persistentSettingsFromLastSave.OsculatingGroundTrackRange.Count >= 2)
        {
            persistentSettingsFromLastSave.OsculatingGroundTrackRange[0] = newRangeStart;
            persistentSettingsFromLastSave.OsculatingGroundTrackRange[1] = newRangeEnd;
        }
        else
        {
            persistentSettingsFromLastSave.OsculatingGroundTrackRange.Add(newRangeStart);
            persistentSettingsFromLastSave.OsculatingGroundTrackRange.Add(newRangeEnd);
        }

        if (setByUser)
        {
            currentSessionUserAppliedSettings.OsculatingGroundTrackRange[0] = newRangeStart;
            currentSessionUserAppliedSettings.OsculatingGroundTrackRange[1] = newRangeEnd;
        }

        foreach(GameObject line in SpacecraftStateUtilities.SpacecraftOrbitLinesList){
            line.GetComponentInChildren<GroundTrackOsculating>().UpdateOrbitLineSegmentCountAndGroundTrackRange();
        }
    }

    public static void SetAttenuateSunLightWithDistance(bool isOn, bool setByUser)
    {
        int value = isOn ? 1 : -1;
        persistentSettingsFromLastSave.AttenuateSunLightWithDistance =
            value;
        if (setByUser)
        {
            currentSessionUserAppliedSettings.AttenuateSunLightWithDistance = value;
        }
        if (!isOn)
        {
            SetSunOrMainLightIntensity((float)persistentSettingsFromLastSave.SunIntensity, false);
        }
    }
    
    public static void SetSunOrMainLightIntensity(float newIntensity, bool setByUser)
    {
        if (VizardGUISettings.MainLight == null)
        {
            VizardGUISettings.MainLight = GameObject.FindWithTag(CelestialBodyStateUtilities.SunMsgAvailable ? "Sun" : "DefaultMainLight");
        }
        if (CelestialBodyStateUtilities.SunMsgAvailable){
            VizardGUISettings.MainLight.GetComponent<SunBuilder>().SetSunIntensityAtEarth(newIntensity);
            
        }else{
            VizardGUISettings.MainLight.GetComponent<Light>().intensity = newIntensity;
        }
        persistentSettingsFromLastSave.SunIntensity = newIntensity;
        if (setByUser)
        {
            currentSessionUserAppliedSettings.SunIntensity = newIntensity;
        }
    }

    public static void SetSpacecraftShaderEmissive(float newValue, bool setByUser)
    {
        persistentSettingsFromLastSave.SpacecraftShadowBrightness = newValue;
        if (setByUser)
        {
            currentSessionUserAppliedSettings.SpacecraftShadowBrightness = newValue;
        }
        foreach(GameObject sc in SpacecraftStateUtilities.SpacecraftList){
            sc.GetComponent<SpacecraftController>().ApplyCurrentEmissionSetting();
        }
    }

    // Apply the launch setting once, without copying scenario choices into the saved preference.
    // Resetting the user's overrides returns each spacecraft to its current recorded appearance.
    internal static void ApplyScenarioSprites(VizSettings settings, bool resetOverrides = false)
    {
        ApplyScenarioSpriteSize(settings);
        string shape = settings?.DefaultSpacecraftSprite;
        if (string.IsNullOrEmpty(shape)) shape = persistentSettingsFromLastSave?.DefaultSpacecraftSprite;
        if (string.IsNullOrEmpty(shape)) shape = defaultSettings.DefaultSpacecraftSprite;
        if (!resetOverrides && shape == defaultSettings.DefaultSpacecraftSprite) return;

        foreach (GameObject sc in SpacecraftStateUtilities.ParentSpacecraftList)
        {
            var craft = sc.GetComponent<SpacecraftController>();
            if (resetOverrides) craft.FollowSpriteScript(shape);
            else craft.UpdateDefaultSprite(shape);
        }
    }
}
