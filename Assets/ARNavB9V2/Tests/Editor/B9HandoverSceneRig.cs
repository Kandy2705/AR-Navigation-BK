using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using ARNavB9V2.Data;
using ARNavB9V2.Handover;
using ARNavB9V2.Indoor;
using ARNavB9V2.Reliability;
using ARNavB9V2.Scene;
using ARNavB9V2.Vps;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ARNavB9V2.Tests
{
    /// <summary>Reflection helpers for driving MonoBehaviour lifecycle methods and private state in EditMode.</summary>
    internal static class TestAccess
    {
        private const BindingFlags Flags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        public static object Call(object target, string method, params object[] args)
        {
            Type type = target.GetType();
            MethodInfo info = null;
            while (type != null && info == null)
            {
                foreach (MethodInfo candidate in type.GetMethods(Flags | BindingFlags.DeclaredOnly))
                {
                    if (candidate.Name == method && candidate.GetParameters().Length == args.Length)
                    {
                        info = candidate;
                        break;
                    }
                }
                type = type.BaseType;
            }
            Assert.NotNull(info, $"{target.GetType().Name}.{method}");
            try
            {
                return info.Invoke(target, args);
            }
            catch (TargetInvocationException exception) when (exception.InnerException != null)
            {
                throw exception.InnerException;
            }
        }

        public static T Get<T>(object target, string field)
        {
            FieldInfo info = FindField(target.GetType(), field);
            return (T)info.GetValue(target);
        }

        public static void Set(object target, string field, object value)
        {
            FieldInfo info = FindField(target.GetType(), field);
            info.SetValue(target, value);
        }

        /// <summary>Runs a coroutine body to its end (or <paramref name="maxSteps"/> yields), ignoring its waits.</summary>
        public static int Drain(IEnumerator routine, int maxSteps = 50)
        {
            int steps = 0;
            while (steps < maxSteps && routine.MoveNext())
                steps++;
            return steps;
        }

        private static FieldInfo FindField(Type type, string field)
        {
            Type current = type;
            while (current != null)
            {
                FieldInfo info = current.GetField(field, Flags | BindingFlags.DeclaredOnly);
                if (info != null)
                    return info;
                current = current.BaseType;
            }
            Assert.Fail($"{type.Name}.{field} not found");
            return null;
        }
    }

    /// <summary>Gate parameters chosen by the test, as the adaptive policy would supply them at runtime.</summary>
    internal sealed class FixedGateSource : IB9HandoverGateParameterSource
    {
        private readonly B9HandoverGateParameters parameters;

        public FixedGateSource(float gpsThreshold, float vpsThreshold, float gpsDwellSeconds, float vpsDwellSeconds)
        {
            parameters = new B9HandoverGateParameters(gpsThreshold, vpsThreshold, gpsDwellSeconds, vpsDwellSeconds);
        }

        public int Calls { get; private set; }

        public B9HandoverGateParameters GetGateParameters(Experiment.B9HarmonyExperimentProfile profile)
        {
            Calls++;
            return parameters;
        }
    }

    /// <summary>
    /// The shipped navigation scene (B9NavigationV2) with its HARMONY stack wired as on the device, except that the
    /// MultiSet localizer is replaced by <see cref="FakeMultiSetLocalizer"/> so the tests raise the SDK callbacks.
    /// The scene is only opened, never saved. Unity does not run Awake/OnEnable/Update in EditMode, so the rig calls
    /// them; Time.unscaledTime does not advance in EditMode, so time-based waits are driven through the timestamps.
    /// </summary>
    internal sealed class B9HandoverSceneRig : IDisposable
    {
        public const string ScenePath = "Assets/ARNavB9V2/Scenes/B9NavigationV2.unity";
        public const string B9MapCode = B9BuildingDefinition.CurrentMapCode;

        public B9SceneContext Foundation;
        public B9OutdoorSceneContext Outdoor;
        public B9IndoorSceneContext Indoor;
        public B9ReliableNavigationController Reliable;
        public B9VpsTransitionController Vps;
        public B10BuildingAuthoring B10;
        public B9BuildingTransitionGeometry Geometry;
        public B9TransitionPdrTracker Pdr;
        public FakeMultiSetLocalizer Localizer;
        public B9BuildingDefinition Building;
        public GameObject SdkRoot;
        public B9MapVisibility MapVisibility;

        public readonly List<B9ReliabilityTransition> Transitions = new List<B9ReliabilityTransition>();
        public readonly List<string> Decisions = new List<string>();
        public readonly List<B9VpsTransitionController.TransitionState> VpsStates =
            new List<B9VpsTransitionController.TransitionState>();

        public static B9HandoverSceneRig Open(bool allowSdkInEditor = false, bool wireReliable = true)
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var rig = new B9HandoverSceneRig
            {
                Foundation = Find<B9SceneContext>(),
                Outdoor = Find<B9OutdoorSceneContext>(),
                Indoor = Find<B9IndoorSceneContext>(),
                Reliable = Find<B9ReliableNavigationController>(),
                Vps = Find<B9VpsTransitionController>(),
                B10 = Find<B10BuildingAuthoring>(),
            };
            rig.Geometry = rig.Foundation.HandoverGeometry;
            rig.Pdr = TestAccess.Get<B9TransitionPdrTracker>(rig.Reliable, "transitionPdr");
            rig.Building = TestAccess.Get<B9BuildingDefinition>(rig.Vps, "building");
            rig.SdkRoot = TestAccess.Get<GameObject>(rig.Vps, "sdkManagerRoot");
            rig.MapVisibility = TestAccess.Get<B9MapVisibility>(rig.Vps, "mapVisibility");
            Assert.NotNull(rig.Pdr);
            Assert.NotNull(rig.Building);

            var localizerObject = new GameObject("Fake MultiSet Localizer");
            rig.Localizer = localizerObject.AddComponent<FakeMultiSetLocalizer>();
            rig.Localizer.SetResult(0.9f, B9MapCode);
            rig.Vps.Configure(
                rig.Building,
                rig.SdkRoot,
                rig.Localizer,
                rig.Outdoor,
                rig.Foundation,
                rig.MapVisibility,
                allowSdkInEditor);
            rig.Vps.StateChanged += state => rig.VpsStates.Add(state);
            rig.Vps.ExperimentDecision += (name, _) => rig.Decisions.Add("vps:" + name);

            TestAccess.Call(rig.Vps, "Awake");
            TestAccess.Call(rig.Vps, "OnEnable");
            TestAccess.Call(rig.Indoor.RouteController, "Awake");
            TestAccess.Call(rig.Pdr, "Awake");
            if (wireReliable)
            {
                TestAccess.Call(rig.Reliable, "Awake");
                TestAccess.Call(rig.Reliable, "OnEnable");
                rig.Reliable.StateChanged += transition => rig.Transitions.Add(transition);
                rig.Reliable.ExperimentDecision += (name, _) => rig.Decisions.Add("rel:" + name);
            }

            return rig;
        }

        /// <summary>One frame of the reliability controller.</summary>
        public void Tick() => TestAccess.Call(Reliable, "Update");

        public void SetGps(Vector3 campusPosition) =>
            Outdoor.LocationProvider.SetSimulatedCampusPosition(campusPosition);

        /// <summary>Makes the current PDR entry look as if it started <paramref name="seconds"/> ago.</summary>
        public void AgePdrEntry(float seconds) =>
            TestAccess.Set(Reliable, "enteredPdrAt", Time.unscaledTime - seconds);

        public Vector3 InnerCampusPoint()
        {
            foreach (BoxCollider box in Geometry.InnerLocalizationVolume.Segments)
            {
                Vector3 point = box.transform.position;
                point.y = 0f;
                if (Geometry.ContainsInnerCampusPoint(point))
                    return point;
            }
            Assert.Fail("No ground point inside the inner B9 volume");
            return Vector3.zero;
        }

        /// <summary>A ground point inside the outer B9 volume but outside the inner one (the entry band).</summary>
        public Vector3 OuterOnlyCampusPoint()
        {
            foreach (BoxCollider box in Geometry.OuterHandoverVolume.Segments)
            {
                for (float x = -5f; x <= 5f; x += 0.5f)
                {
                    Vector3 point = box.transform.TransformPoint(new Vector3(x, 0f, 0f));
                    point.y = 0f;
                    if (Geometry.ContainsOuterCampusPoint(point) && !Geometry.ContainsInnerCampusPoint(point))
                        return point;
                }
            }
            Assert.Fail("No ground point in the outer-only band of B9");
            return Vector3.zero;
        }

        public Vector3 B10InnerCampusPoint()
        {
            foreach (BoxCollider box in B10.InnerScanVolume.Segments)
            {
                Vector3 point = box.transform.position;
                if (B10.ContainsInnerCampusPoint(point))
                    return point;
            }
            Assert.Fail("No point inside the inner B10 volume");
            return Vector3.zero;
        }

        public Vector3 MapToCampus(Vector3 mapPoint) => Geometry.PrimaryPortal.MapWorldToCampusPoint(mapPoint);

        public Vector3 CampusToMap(Vector3 campusPoint) => Geometry.PrimaryPortal.CampusToMapWorldPoint(campusPoint);

        public B9RoomAnchor Room(string roomId)
        {
            foreach (B9RoomAnchor anchor in Foundation.RoomAnchors)
            {
                if (anchor != null && anchor.RoomId == roomId)
                    return anchor;
            }
            Assert.Fail(roomId);
            return null;
        }

        /// <summary>The first authored outdoor destination the route can resolve (left unselected).</summary>
        public string FindOutdoorDestinationId()
        {
            var catalog = TestAccess.Get<B9CampusDestinationCatalog>(Outdoor.RouteController, "campusDestinations");
            Assert.NotNull(catalog);
            foreach (B9CampusDestinationCatalog.Destination destination in catalog.Destinations)
            {
                if (destination == null || string.IsNullOrWhiteSpace(destination.Id))
                    continue;
                if (destination.Id.StartsWith("B9", StringComparison.OrdinalIgnoreCase)
                    || destination.Id.StartsWith("B10", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (Outdoor.RouteController.SetOutdoorDestination(destination.Id))
                {
                    Outdoor.RouteController.CancelNavigation();
                    return destination.Id.Trim().ToUpperInvariant();
                }
            }
            Assert.Fail("No outdoor destination resolves");
            return null;
        }

        /// <summary>
        /// Raises MultiSet's success callback and runs the controller's post-pose coroutine to its end.
        /// The copy Unity started is stopped so the scene is not touched after the test.
        /// </summary>
        public int RaiseVpsSuccessAndSettle(int maxSteps = 50)
        {
            Localizer.LocalizationSuccess.Invoke();
            Vps.StopAllCoroutines();
            return TestAccess.Drain((IEnumerator)TestAccess.Call(Vps, "CompleteIndoorHandoverAfterSdkPose"), maxSteps);
        }

        /// <summary>Runs the SDK start coroutine body (sign-in check, enable, LocalizeFrame) to its end.</summary>
        public int RunSdkStart(int maxSteps = 50)
        {
            Vps.StopAllCoroutines();
            return TestAccess.Drain((IEnumerator)TestAccess.Call(Vps, "StartOfficialMultiSetLocalization"), maxSteps);
        }

        /// <summary>Lets VPS gates pass without waiting: dwell 0 s (time does not advance in EditMode).</summary>
        public FixedGateSource UseImmediateGates(float gpsThreshold = 0.70f, float vpsThreshold = 0.72f)
        {
            var source = new FixedGateSource(gpsThreshold, vpsThreshold, 0f, 0f);
            Vps.SetGateParameterSource(source);
            Reliable.SetGateParameterSource(source);
            return source;
        }

        public void Dispose()
        {
            if (Vps != null)
                Vps.StopAllCoroutines();
            if (Localizer != null)
                Object.DestroyImmediate(Localizer.gameObject);
        }

        private static T Find<T>() where T : Object
        {
            T found = Object.FindFirstObjectByType<T>(FindObjectsInactive.Include);
            Assert.NotNull(found, typeof(T).Name);
            return found;
        }
    }
}
