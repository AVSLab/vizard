/*
 ISC License

 Copyright (c) 2026, Autonomous Vehicle Systems Lab, University of Colorado at Boulder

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
#if UNITY_INCLUDE_TESTS
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.AddressableAssets.ResourceLocators;
using UnityEngine.ResourceManagement;
using UnityEngine.ResourceManagement.ResourceLocations;
using UnityEngine.ResourceManagement.ResourceProviders;
using VizProtobufferMessage;
using Bodies = CelestialBodyStateUtilities;

/// <summary>
/// Play Mode tests for the relative order of planet creation, camera selection and HD loading.
/// Supply small materials through the real Addressables callback without installing an HD catalog.
/// </summary>
public class AtmosphereLoadingTests : PlaybackTestFixture
{
    private sealed class OpNavScene : ScenarioSceneManager
    {
        public int Captures;
        internal override void CaptureOpNavImage(AtomicImageBuffer request) => Captures++;
    }

    private OpNavScene scene;

    private static readonly string[] Planets = { "earth", "mars", "venus" };

    // Addressables caches providers by ID across test cases. Keep the same provider for all requests.
    private sealed class DeferredMaterials : ResourceProviderBase
    {
        public readonly Dictionary<string, ProvideHandle> Pending = new Dictionary<string, ProvideHandle>();

        public override void Provide(ProvideHandle handle)
        {
            Pending.Add(handle.Location.PrimaryKey, handle);
        }
    }

    private static readonly DeferredMaterials Provider = new DeferredMaterials();
    private readonly List<Material> supplied = new List<Material>();
    private ResourceLocationMap locations;

    // Both values persist across scenes. Isolate them without adding test hooks to the player.
    private static readonly FieldInfo Cache = typeof(Bodies).GetField(
        "AtmosphereMaterials", BindingFlags.Static | BindingFlags.NonPublic);
    private static readonly FieldInfo FirstMessage = typeof(MessageList).GetField(
        "firstMessage", BindingFlags.Static | BindingFlags.NonPublic);
    private object previousCache;
    private object previousFirstMessage;
    private List<GameObject> previousBodies;
    private bool previousCatalogsLoaded;
    private bool previousUseAtmosphere;
    private (bool sun, bool local, bool spacecraft) previousView;

    private static string Key(string planet) => $"Mesh_{planet}Material_HD";

    [OneTimeSetUp]
    public void RegisterMaterials()
    {
        Assert.That(Cache, Is.Not.Null, "Could not isolate the planet material cache.");
        Assert.That(FirstMessage, Is.Not.Null, "Could not isolate the first simulation message.");
        Addressables.InitializeAsync().WaitForCompletion();
        locations = new ResourceLocationMap(nameof(AtmosphereLoadingTests));
        foreach (string planet in Planets)
        {
            string key = Key(planet);
            locations.Add(key, new ResourceLocationBase(key, key, Provider.ProviderId, typeof(Material)));
        }
        Addressables.ResourceManager.ResourceProviders.Add(Provider);
        Addressables.AddResourceLocator(locations);
    }

    [OneTimeTearDown]
    public void UnregisterMaterials()
    {
        Addressables.RemoveResourceLocator(locations);
        Addressables.ResourceManager.ResourceProviders.Remove(Provider);
    }

    [SetUp]
    public void SetUp()
    {
        previousCache = Cache.GetValue(null);
        previousFirstMessage = FirstMessage.GetValue(null);
        previousBodies = Bodies.CelestialBodiesList;
        previousCatalogsLoaded = GoodEnoughAddressables.AllRemoteCatalogsLoaded;
        previousUseAtmosphere = VizardGUISettings.UseAtmosphereShaderIfAvailable;
        previousView = (Bodies.SunMsgAvailable, Bodies.ViewIsLocal, Bodies.ViewIsSpacecraftLocal);

        Cache.SetValue(null, new Dictionary<string, Material>());
        FirstMessage.SetValue(null, new VizMessage());
        Bodies.CelestialBodiesList = new List<GameObject>();
        Bodies.SunMsgAvailable = false;
        Bodies.ViewIsLocal = true;
        Bodies.ViewIsSpacecraftLocal = false;
        GoodEnoughAddressables.AllRemoteCatalogsLoaded = true;
        VizardGUISettings.UseAtmosphereShaderIfAvailable = true;

        var root = new GameObject("OpNav scene");
        root.SetActive(false); // Skip scene setup and drive the capture request explicitly.
        scene = root.AddComponent<OpNavScene>();
    }

    private static void StartLoads()
    {
        Bodies.LoadAllAtmosphereMaterials();
        Assert.That(Provider.Pending.Keys, Is.EquivalentTo(System.Array.ConvertAll(Planets, Key)));
    }

    [TearDown]
    public void RestoreState()
    {
        try
        {
            if (scene) Object.DestroyImmediate(scene.gameObject);
            foreach (GameObject body in Bodies.CelestialBodiesList)
            {
                foreach (var helper in body.GetComponentsInChildren<AtmosphereShaderHelper>(true))
                {
                    Object.DestroyImmediate(helper.PlanetMaterial);
                }
                Object.DestroyImmediate(body);
            }
            Bodies.CelestialBodiesList.Clear();

            // Resolve outstanding requests before releasing their assets and the cached clones.
            foreach (string planet in Planets)
            {
                if (Provider.Pending.ContainsKey(Key(planet)))
                {
                    Complete(planet);
                }
                Object.DestroyImmediate(Bodies.AtmosphereMaterialAvailable(planet));
            }
            foreach (Material material in supplied)
            {
                Addressables.Release(material);
                Object.DestroyImmediate(material);
            }
            supplied.Clear();
        }
        finally
        {
            Cache.SetValue(null, previousCache);
            FirstMessage.SetValue(null, previousFirstMessage);
            Bodies.CelestialBodiesList = previousBodies;
            GoodEnoughAddressables.AllRemoteCatalogsLoaded = previousCatalogsLoaded;
            VizardGUISettings.UseAtmosphereShaderIfAvailable = previousUseAtmosphere;
            (Bodies.SunMsgAvailable, Bodies.ViewIsLocal, Bodies.ViewIsSpacecraftLocal) = previousView;
        }
    }

    private void Complete(string planet)
    {
        string key = Key(planet);
        ProvideHandle handle = Provider.Pending[key];
        var material = new Material(Shader.Find("Standard")) { name = key, mainTexture = Texture2D.blackTexture };
        supplied.Add(material);
        Provider.Pending.Remove(key);
        handle.Complete(material, true, null);
    }

    private static PlanetController CreatePlanet(string name)
    {
        var bodies = MessageList.FirstMessage.CelestialBodies;
        bodies.Add(new VizMessage.Types.CelestialBody { BodyName = name });
        var body = Object.Instantiate(Resources.Load<GameObject>("Prefabs/CelestialBodyTemplate"));
        body.SetActive(false); // Drive loading and camera events explicitly, without advancing playback.
        var planet = body.GetComponent<PlanetController>();
        planet.InitializeCelestialBody(bodies.Count - 1, name, isCustom: false, inTestMode: true);
        return planet;
    }

    private static void Select(PlanetController planet)
    {
        Bodies.AdjustAtmosphereSettingsForNewCameraTarget(planet.gameObject, null, false);
    }

    private static Material RenderedMaterial(PlanetController planet) =>
        planet.planetModel.GetComponent<MeshRenderer>().sharedMaterial;

    private static void AssertStandard(PlanetController planet)
    {
        var standard = Resources.Load<Material>($"Materials/CelestialBodies/Mesh_{planet.bodyDictionaryKey}Material");
        Assert.That(RenderedMaterial(planet), Is.SameAs(standard));
        Assert.That(planet.planetModel.GetComponent<AtmosphereShaderHelper>(), Is.Null);
    }

    private static void AssertAtmosphere(PlanetController planet)
    {
        Assert.That(Bodies.AtmosphereMaterialAvailable(planet.bodyDictionaryKey), Is.Not.Null);
        var material = RenderedMaterial(planet);
        Assert.That(material.name, Does.StartWith(Key(planet.bodyDictionaryKey)));
        Assert.That(material.mainTexture, Is.SameAs(Texture2D.blackTexture));
        var helpers = planet.planetModel.GetComponents<AtmosphereShaderHelper>();
        Assert.That(helpers, Has.Length.EqualTo(1));
        Assert.That(helpers[0].HDatmosphere, Is.True);
        Assert.That(helpers[0].PlanetMaterial, Is.SameAs(material));
        Assert.That(helpers[0].GetAtmosphereSettings(),
            Is.EqualTo(Bodies.BodySpecificAtmosphereSettings[planet.bodyDictionaryKey]));
    }

    private const double ExposureInterval = 85_400_000_000; // [ns] First scheduled Earth image in postProcessingTest1.

    private void WithPlaybackClock(System.Action<ItsAboutTime, InstrumentCameraMethods, VizMessage.Types.TimeStamp> check)
    {
        var previous = (VizardGUISettings.PlaybackManager, VizardGUISettings.StartupCount,
            VizardGUISettings.AssetLoadingComplete, DataManager.FirstMessageDisplayed, DataManager.IsLiveSim,
            DataManager.InNoDisplayMode, DataManager.DisplayMostRecentMessage, MessageList.PlaybackPaused);
        var host = new GameObject("Playback clock", typeof(RectTransform));
        try
        {
            DataManager.IsLiveSim = DataManager.InNoDisplayMode = MessageList.PlaybackPaused = false;
            VizardGUISettings.AssetLoadingComplete = DataManager.FirstMessageDisplayed = true;
            VizardGUISettings.StartupCount = 10;
            for (int i = 0; i < 3; i++)
                MessageList.AddLiveMessage(new VizMessage
                {
                    CurrentTime = new VizMessage.Types.TimeStamp
                    {
                        FrameNumber = 854 + i, SimTimeElapsed = ExposureInterval + i * 100_000_000 // [ns]
                    }
                });
            MessageList.CurrentIndex = 0;

            var clock = host.AddComponent<ItsAboutTime>();
            VizardGUISettings.PlaybackManager = clock;
            clock.simTimeElapsedText = clock.playbackSpeedText = host.AddComponent<TMPro.TextMeshProUGUI>();
            clock.fpsDisplay = scene.gameObject; // Inactive. Drive the real scheduler without rendering to disk.
            var instrument = scene.gameObject.AddComponent<InstrumentCameraMethods>();
            check(clock, instrument, MessageList.CurrentMessage.CurrentTime);
        }
        finally
        {
            Object.DestroyImmediate(host);
            (VizardGUISettings.PlaybackManager, VizardGUISettings.StartupCount,
                VizardGUISettings.AssetLoadingComplete, DataManager.FirstMessageDisplayed, DataManager.IsLiveSim,
                DataManager.InNoDisplayMode, DataManager.DisplayMostRecentMessage, MessageList.PlaybackPaused) = previous;
        }
    }

    [TestCase("earth")]
    [TestCase("mars")]
    [TestCase("venus")]
    public void ScheduledExposureWaitsForSelectedAtmosphereAndSavesOnce(string name)
    {
        WithPlaybackClock((clock, camera, due) =>
        {
            StartLoads();
            CreatePlanet(name == "earth" ? "mars" : "earth");
            var planet = CreatePlanet(name);
            Select(planet);
            Assert.IsFalse(camera.ScheduleImage(due, ExposureInterval), "Premature exposure");
            Assert.IsFalse(camera.ScheduleImage(due, ExposureInterval));
            Complete(name);
            AssertAtmosphere(planet);
            Assert.IsTrue(camera.ScheduleImage(due, ExposureInterval), "The waiting sample was consumed");
            Assert.IsFalse(camera.ScheduleImage(due, ExposureInterval), "Duplicate exposure");
        });
    }

    [Test]
    public void ScheduledExposureHoldsPlaybackThroughPhysicsTicksUntilBothCamerasCanRender()
    {
        WithPlaybackClock((clock, camera, due) =>
        {
            StartLoads();
            Select(CreatePlanet("earth"));
            var other = scene.gameObject.AddComponent<InstrumentCameraMethods>();
            camera.ScheduleImage(due, ExposureInterval);
            other.ScheduleImage(due, ExposureInterval);
            clock.SendMessage("LateUpdate", SendMessageOptions.DontRequireReceiver);
            clock.SendMessage("FixedUpdate");
            Complete("earth");
            clock.SendMessage("FixedUpdate");
            Assert.AreSame(due, MessageList.CurrentMessage.CurrentTime, "Advanced before the camera update");
            Assert.IsFalse(MessageList.PlaybackPaused);
            Assert.IsTrue(camera.ScheduleImage(due, ExposureInterval));
            Assert.IsTrue(other.ScheduleImage(due, ExposureInterval));
            clock.SendMessage("LateUpdate", SendMessageOptions.DontRequireReceiver);
            clock.SendMessage("FixedUpdate");
            Assert.AreEqual(1, MessageList.CurrentIndex);
        });
    }

    [Test]
    public void ScheduledExposureDoesNotBlockASeekOrConsumeTheNextVisit()
    {
        WithPlaybackClock((clock, camera, due) =>
        {
            StartLoads();
            Select(CreatePlanet("mars"));
            Assert.IsFalse(camera.ScheduleImage(due, ExposureInterval));
            clock.SendMessage("LateUpdate", SendMessageOptions.DontRequireReceiver);
            clock.GoToMessage("2");
            clock.SendMessage("FixedUpdate");
            Assert.AreEqual(2, MessageList.CurrentIndex);
            Assert.IsFalse(camera.ScheduleImage(MessageList.CurrentMessage.CurrentTime, ExposureInterval));
            Complete("mars");
            clock.GoToMessage("1");
            Assert.IsTrue(camera.ScheduleImage(due, ExposureInterval));
        });
    }

    [Test]
    public void ScheduledExposureReleasesTheClockIfTheCameraStopsRequestingImages()
    {
        WithPlaybackClock((clock, camera, due) =>
        {
            StartLoads();
            Select(CreatePlanet("venus"));
            camera.ScheduleImage(due, ExposureInterval);
            clock.SendMessage("LateUpdate", SendMessageOptions.DontRequireReceiver);
            clock.SendMessage("FixedUpdate");
            Assert.AreEqual(0, MessageList.CurrentIndex);
            Object.DestroyImmediate(camera);
            clock.SendMessage("LateUpdate", SendMessageOptions.DontRequireReceiver);
            clock.SendMessage("FixedUpdate");
            Assert.AreEqual(1, MessageList.CurrentIndex);
        });
    }

    [Test]
    public void ScheduledExposureWithoutAnInstalledCatalogDoesNotDelayPlayback()
    {
        WithPlaybackClock((clock, camera, due) =>
        {
            GoodEnoughAddressables.AllRemoteCatalogsLoaded = false;
            Select(CreatePlanet("earth"));
            Assert.IsTrue(camera.ScheduleImage(due, ExposureInterval));
            clock.SendMessage("FixedUpdate");
            Assert.AreEqual(1, MessageList.CurrentIndex);
        });
    }

    [Test]
    public void ScheduledExposureDoesNotMakeRealTimePlaybackSkipAheadAfterLoading()
    {
        WithPlaybackClock((clock, camera, due) =>
        {
            StartLoads();
            Select(CreatePlanet("earth"));
            clock.dataRateDisplay = scene.gameObject;
            clock.TogglePlaybackMode(true);
            var anchor = typeof(ItsAboutTime).GetField("systemRestartTime",
                BindingFlags.Instance | BindingFlags.NonPublic);
            anchor.SetValue(clock, System.DateTime.Now.AddSeconds(-2));
            camera.ScheduleImage(due, ExposureInterval);
            clock.SendMessage("LateUpdate", SendMessageOptions.DontRequireReceiver);
            clock.SendMessage("FixedUpdate");
            Assert.AreSame(due, MessageList.CurrentMessage.CurrentTime);
            Complete("earth");
            var beforeRelease = System.DateTime.Now;
            Assert.IsTrue(camera.ScheduleImage(due, ExposureInterval));
            clock.SendMessage("LateUpdate", SendMessageOptions.DontRequireReceiver);
            Assert.That((System.DateTime)anchor.GetValue(clock), Is.GreaterThanOrEqualTo(beforeRelease));
        });
    }

    [Test]
    public void ScheduledExposureTimesOutOnceAndResumesWithTheStandardMaterial()
    {
        WithPlaybackClock((clock, camera, due) =>
        {
            StartLoads();
            var earth = CreatePlanet("earth");
            Select(earth);
            Assert.IsFalse(camera.ScheduleImage(due, ExposureInterval));
            clock.SendMessage("LateUpdate", SendMessageOptions.DontRequireReceiver);
            var start = typeof(ItsAboutTime).GetField("exposureWaitStart",
                BindingFlags.Instance | BindingFlags.NonPublic);
            start.SetValue(clock, Time.realtimeSinceStartupAsDouble - 6); // [s]
            Assert.IsFalse(camera.ScheduleImage(due, ExposureInterval), "Cold playback can exceed the live timeout");
            clock.SendMessage("LateUpdate", SendMessageOptions.DontRequireReceiver);
            start.SetValue(clock, Time.realtimeSinceStartupAsDouble - 15); // [s]
            Assert.IsTrue(camera.ScheduleImage(due, ExposureInterval));
            Assert.IsFalse(camera.ScheduleImage(due, ExposureInterval));
            clock.SendMessage("LateUpdate", SendMessageOptions.DontRequireReceiver);
            clock.SendMessage("FixedUpdate");
            Assert.AreEqual(1, MessageList.CurrentIndex);
            Complete("earth");
            AssertStandard(earth);
        });
    }

    [Test]
    public void UnscheduledFramesAndLiveOrDepthCamerasDoNotWaitForColorMaterials()
    {
        WithPlaybackClock((clock, camera, due) =>
        {
            StartLoads();
            Select(CreatePlanet("mars"));
            Assert.IsFalse(camera.ScheduleImage(due, ExposureInterval * 2));
            clock.SendMessage("LateUpdate", SendMessageOptions.DontRequireReceiver);
            clock.SendMessage("FixedUpdate");
            Assert.AreEqual(1, MessageList.CurrentIndex);
            DataManager.IsLiveSim = true;
            Assert.IsTrue(camera.ScheduleImage(due.Clone(), ExposureInterval));
            DataManager.IsLiveSim = false;
            typeof(InstrumentCameraMethods).GetField("takeDepthImage", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(camera, true);
            Assert.IsTrue(camera.ScheduleImage(due.Clone(), ExposureInterval));
        });
    }

    [TestCase("earth")]
    [TestCase("mars")]
    [TestCase("venus")]
    public void FirstOpNavCaptureWaitsOnlyForTheSelectedAtmosphere(string name)
    {
        StartLoads();
        CreatePlanet(name == "earth" ? "mars" : "earth");
        var planet = CreatePlanet(name);
        Select(planet);

        scene.TryCaptureOpNavImage(100);
        Assert.That(scene.Captures, Is.Zero);
        Complete(name);
        AssertAtmosphere(planet);

        scene.TryCaptureOpNavImage(100.5);
        Assert.That(scene.Captures, Is.EqualTo(1), "Unrelated materials must not delay the camera.");
    }

    [Test]
    public void OpNavWaitsThroughCatalogDiscoveryAndMaterialLoading()
    {
        var loading = typeof(GoodEnoughAddressables).GetProperty("CatalogsLoading",
            BindingFlags.Static | BindingFlags.NonPublic);
        var mars = CreatePlanet("mars");
        Select(mars);
        GoodEnoughAddressables.AllRemoteCatalogsLoaded = false;
        bool previousLoading = GoodEnoughAddressables.CatalogsLoading;
        loading.SetValue(null, true);
        try
        {
            scene.TryCaptureOpNavImage(0);
            Assert.That(scene.Captures, Is.Zero);
        }
        finally
        {
            loading.SetValue(null, previousLoading);
        }

        GoodEnoughAddressables.AllRemoteCatalogsLoaded = true;
        StartLoads();
        scene.TryCaptureOpNavImage(1);
        Assert.That(scene.Captures, Is.Zero);
        Complete("mars");
        scene.TryCaptureOpNavImage(2);
        Assert.That(scene.Captures, Is.EqualTo(1));
        AssertAtmosphere(mars);
    }

    [Test]
    public void OpNavProjectsTheLoadedAtmosphereBeforeTheNextPhysicsTick()
    {
        bool previousNoDisplay = DataManager.InNoDisplayMode;
        try
        {
            DataManager.InNoDisplayMode = true;
            MessageList.ResetForTests();
            MessageList.AddMessage(0, new VizMessage
            {
                CurrentTime = new VizMessage.Types.TimeStamp { SimTimeElapsed = 60e9 } // [ns]
            });
            StartLoads();
            var mars = CreatePlanet("mars");
            Select(mars);
            Complete("mars");

            var material = RenderedMaterial(mars);
            foreach (float radius in new[] { 25f, 40f }) // [Unity units]
            {
                mars.transform.position = Vector3.forward * (radius * 3);
                mars.SetScale(radius);
                Assert.That((Vector3)material.GetVector("v3Translate"), Is.EqualTo(mars.transform.position));
                Assert.That(material.GetFloat("fInnerRadius"), Is.EqualTo(radius));
                Assert.That(material.GetFloat("fOuterRadius"),
                    Is.EqualTo(radius * Bodies.BodySpecificAtmosphereSettings["mars"][6]).Within(1e-4f));
                Assert.That(material.GetFloat("_CloudOffset"), Is.Positive);
            }
        }
        finally
        {
            MessageList.ResetForTests();
            DataManager.InNoDisplayMode = previousNoDisplay;
        }
    }

    [Test]
    public void OpNavWithoutCatalogCapturesImmediately()
    {
        GoodEnoughAddressables.AllRemoteCatalogsLoaded = false;
        var mars = CreatePlanet("mars");
        Select(mars);

        scene.TryCaptureOpNavImage(0);

        Assert.That(scene.Captures, Is.EqualTo(1));
        AssertStandard(mars);
    }

    [Test]
    public void FailedAtmosphereLoadReleasesThePendingOpNavCapture()
    {
        StartLoads();
        var mars = CreatePlanet("mars");
        Select(mars);
        scene.TryCaptureOpNavImage(0);
        Assert.That(scene.Captures, Is.Zero);

        string key = Key("mars");
        ProvideHandle handle = Provider.Pending[key];
        Provider.Pending.Remove(key);
        var failure = new System.InvalidOperationException("Simulated missing atmosphere bundle");
        var previous = ResourceManager.ExceptionHandler;
        try
        {
            ResourceManager.ExceptionHandler = (operation, error) =>
            {
                if (error != failure) previous?.Invoke(operation, error);
            };
            handle.Complete<Material>(null, false, failure);
            // Addressables defers failed completions until its next update.
            var tick = Addressables.ResourceManager.CreateCompletedOperation(true, null);
            tick.WaitForCompletion();
            Addressables.Release(tick);
        }
        finally
        {
            ResourceManager.ExceptionHandler = previous;
        }

        scene.TryCaptureOpNavImage(0.1);
        Assert.That(scene.Captures, Is.EqualTo(1));
        AssertStandard(mars);
    }

    [Test]
    public void OpNavTimeoutKeepsTheStandardMaterialForLaterExposures()
    {
        StartLoads();
        var mars = CreatePlanet("mars");
        Select(mars);
        scene.TryCaptureOpNavImage(20);
        scene.TryCaptureOpNavImage(24.9);
        Assert.That(scene.Captures, Is.Zero);

        scene.TryCaptureOpNavImage(25);
        Assert.That(scene.Captures, Is.EqualTo(1));
        Complete("mars");
        scene.TryCaptureOpNavImage(26);

        Assert.That(scene.Captures, Is.EqualTo(2));
        AssertStandard(mars);
    }

    [TestCase("earth")]
    [TestCase("mars")]
    [TestCase("venus")]
    public void MaterialArrivingAfterSelectionUpgradesExistingPlanet(string name)
    {
        StartLoads();
        var planet = CreatePlanet(name);
        Select(planet);
        AssertStandard(planet);

        Complete(name);

        AssertAtmosphere(planet);
    }

    [TestCase("earth")]
    [TestCase("mars")]
    [TestCase("venus")]
    public void MaterialReadyBeforePlanetCreationIsUsedOnSelection(string name)
    {
        StartLoads();
        Complete(name);
        var planet = CreatePlanet(name);
        Select(planet);

        scene.TryCaptureOpNavImage(0);
        Assert.That(scene.Captures, Is.EqualTo(1));
        AssertAtmosphere(planet);
    }

    [Test]
    public void SwitchingTargetsDuringLoadingOnlyEnablesTheNewTarget()
    {
        StartLoads();
        var earth = CreatePlanet("earth");
        var mars = CreatePlanet("mars");
        Select(earth);
        Select(mars);

        Complete("earth");
        AssertStandard(earth);
        AssertStandard(mars);
        Complete("mars");
        AssertStandard(earth);
        AssertAtmosphere(mars);
    }

    [Test]
    public void EnteringSolarSystemViewDuringLoadingDefersAtmosphereUntilReselection()
    {
        StartLoads();
        var planet = CreatePlanet("venus");
        Select(planet);
        MainCameraUtilities.SolarSystemViewRequested();

        Complete("venus");
        AssertStandard(planet);

        Bodies.ViewIsLocal = true;
        Select(planet);
        AssertAtmosphere(planet);
    }

    [Test]
    public void LateMaterialForSpacecraftParentPreservesPausedPlayback()
    {
        StartLoads();
        var earth = CreatePlanet("earth");
        var spacecraft = Object.Instantiate(Resources.Load<GameObject>("Prefabs/basiliskSpacecraftTemplate"),
            earth.transform);
        spacecraft.GetComponent<SpacecraftController>().spacecraftParentBodyIndex = earth.planetIndex;
        Bodies.ViewIsSpacecraftLocal = true;
        Bodies.AdjustAtmosphereSettingsForNewCameraTarget(spacecraft, null, true);

        var playback = (MessageList.CurrentIndex, MessageList.PlaybackPaused);
        var startup = (VizardGUISettings.StartupCount, VizardGUISettings.AssetLoadingComplete);
        try
        {
            // ItsAboutTime finishes startup on the tenth tick. A late asset must not restart playback.
            VizardGUISettings.StartupCount = 10;
            VizardGUISettings.AssetLoadingComplete = true;
            MessageList.CurrentIndex = 17;
            MessageList.PlaybackPaused = true;

            Complete("earth");

            AssertAtmosphere(earth);
            Assert.That(MessageList.CurrentIndex, Is.EqualTo(17));
            Assert.That(MessageList.PlaybackPaused, Is.True);
        }
        finally
        {
            (MessageList.CurrentIndex, MessageList.PlaybackPaused) = playback;
            (VizardGUISettings.StartupCount, VizardGUISettings.AssetLoadingComplete) = startup;
        }
    }

    [Test]
    public void DisabledAtmospheresKeepTheStandardMaterial()
    {
        StartLoads();
        VizardGUISettings.UseAtmosphereShaderIfAvailable = false;
        var planet = CreatePlanet("earth");
        Select(planet);
        scene.TryCaptureOpNavImage(0);
        Assert.That(scene.Captures, Is.EqualTo(1));
        Complete("earth");

        AssertStandard(planet);
    }

    [Test]
    public void ExcessiveEllipticityRejectsLateAtmospheres()
    {
        StartLoads();
        string previousConsole = VizardGUISettings.ConsoleMsgText;
        try
        {
            var planet = CreatePlanet("venus");
            planet.ellipticity = 0.02f; // Above the supported flattening of 0.01.
            Select(planet);
            scene.TryCaptureOpNavImage(0);
            Assert.That(scene.Captures, Is.EqualTo(1));
            Complete("venus");

            AssertStandard(planet);
        }
        finally
        {
            VizardGUISettings.ConsoleMsgText = previousConsole;
        }
    }

    [Test]
    public void LateMaterialDoesNotReplaceACustomModelTexture()
    {
        StartLoads();
        var planet = CreatePlanet("mars");
        Select(planet);
        var replacement = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        var customMaterial = Resources.Load<Material>("Materials/CelestialBodies/Mesh_moonMaterial");
        replacement.GetComponent<Renderer>().sharedMaterial = customMaterial;
        planet.FinalizeAppliedModel(replacement, true);
        scene.TryCaptureOpNavImage(0);
        Assert.That(scene.Captures, Is.EqualTo(1));

        Complete("mars");
        Select(planet);

        Assert.That(customMaterial, Is.Not.Null);
        Assert.That(RenderedMaterial(planet), Is.SameAs(customMaterial));
        Assert.That(replacement.GetComponent<AtmosphereShaderHelper>(), Is.Null);
    }

    [TestCase("earth")]
    [TestCase("mars")]
    [TestCase("venus")]
    public void DirectCommWaitsForTheSelectedAtmosphereBeforePreparingTheCapture(string name)
    {
        var previous = (DataManager.InNoDisplayMode, DataManager.FirstMessageDisplayed,
            VizardGUISettings.AssetLoadingComplete, DataManager.DisplayMostRecentMessage);
        var listener = new GameObject("DirectComm").AddComponent<DirectCommunicationController>();
        Task<byte[]> pending = null;
        try
        {
            DataManager.InNoDisplayMode = false;
            DataManager.FirstMessageDisplayed = VizardGUISettings.AssetLoadingComplete = true;
            MessageList.AddLiveMessage(new VizMessage());
            MessageList.AddLiveMessage(new VizMessage());
            MessageList.CurrentIndex = 0;
            StartLoads();
            CreatePlanet(name == "earth" ? "mars" : "earth");
            var planet = CreatePlanet(name);
            Select(planet);
            pending = Task.Run(() => AtomicImageBuffer.RequestScreenshot(1, CancellationToken.None));
            Assert.IsTrue(SpinWait.SpinUntil(() => AtomicImageBuffer.IsRequestPending, 2000));
            listener.SendMessage("FixedUpdate");
            Assert.Zero(MessageList.CurrentIndex, "The sensor must wait for its selected material.");
            Complete(name);
            AssertAtmosphere(planet);
            listener.SendMessage("FixedUpdate");
            Assert.AreEqual(1, MessageList.CurrentIndex, "Unrelated downloads must not delay the exposure.");
        }
        finally
        {
            AtomicImageBuffer.Pending?.Complete(null);
            pending?.Wait(2000);
            Object.DestroyImmediate(listener.gameObject);
            (DataManager.InNoDisplayMode, DataManager.FirstMessageDisplayed,
                VizardGUISettings.AssetLoadingComplete, DataManager.DisplayMostRecentMessage) = previous;
        }
    }
}
#endif
