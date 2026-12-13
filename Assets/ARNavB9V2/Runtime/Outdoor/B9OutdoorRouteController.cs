using System;
using System.Collections.Generic;
using ARNavB9V2.Data;
using ARNavB9V2.Scene;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;

namespace ARNavB9V2.Outdoor
{
    [DefaultExecutionOrder(0)]
    [DisallowMultipleComponent]
    public sealed class B9OutdoorRouteController : MonoBehaviour
    {
        public enum RouteState
        {
            NoDestination,
            WaitingForGps,
            Calculating,
            NavigatingToB9Entrance,
            ArrivedAtB9Entrance,
            RouteUnavailable,
        }

        [SerializeField] private B9BuildingDefinition building;
        [SerializeField] private B9OutdoorMapDefinition outdoorMap;
        [SerializeField] private B9OutdoorLocationProvider locationProvider;
        [SerializeField] private Transform b9EntranceAnchor;
        [SerializeField] private B9CampusDestinationCatalog campusDestinations;

        /// <summary>Same search radius the editor builder uses to put authored anchors on the NavMesh.</summary>
        private const float RuntimeAnchorSnapMeters = 18f;

        /// <summary>
        /// A re-route switches to another gate of the destination only when that gate is at least this much nearer,
        /// so two gates at about the same distance do not make the route flip back and forth.
        /// </summary>
        public const float TargetSwitchMarginMeters = 5f;

        /// <summary>
        /// Added to the straight-line distance of an entrance or gate the NavMesh cannot reach, so any reachable one
        /// wins: a straight line is always shorter than a walked path and would otherwise pick an unreachable door,
        /// whose route then fails and is drawn as one straight line through the buildings.
        /// </summary>
        public const float UnreachablePenaltyMeters = 100000f;

        /// <summary>
        /// When the destination is further than the usual sample radius from the NavMesh, the route goes to the
        /// nearest walkable point within this distance and ends with a short straight segment to the door.
        /// </summary>
        public const float FarDestinationSampleMeters = 40f;

        private B9CampusDestinationCatalog authoredCampusDestinations;
        [SerializeField] private List<B9OutdoorDestinationAnchor> destinationAnchors =
            new List<B9OutdoorDestinationAnchor>();
        [SerializeField] private B10EntranceGroup b10Entrances;
        [SerializeField] private B10BuildingAuthoring b10Building;
        [SerializeField] private NavMeshSurface schoolGroundNavMesh;
        [SerializeField] private B9RouteRibbonRenderer ribbonRenderer;
        [SerializeField] private string selectedRoomId = "B9-104";
        [SerializeField] private string selectedDestinationId = "B9";
        [Tooltip("Guide to the serialized room (B9-104) as soon as the scene starts, as the paper trials did. "
                 + "Off for the app: nothing is guided until the user picks a destination.")]
        [SerializeField] private bool routeToDefaultRoomOnStart;
        [SerializeField] private float routeRefreshSeconds = 0.6f;
        [SerializeField] private float routeRefreshDistanceMeters = 1.25f;
        [SerializeField] private float minimumStartSampleRadiusMeters = 4f;
        [SerializeField] private float maximumStartSampleRadiusMeters = 18f;
        [SerializeField] private float entranceSampleRadiusMeters = 8f;

        [Header("Route start")]
        [Tooltip("Start the drawn route under the AR camera instead of at the raw GPS fix. The pose controller pulls "
                 + "the camera to GPS and ARKit/ARCore track every step in between, so the camera is a far steadier "
                 + "estimate of where the user stands than a fix with 10-15 m error; the route then starts at the "
                 + "user's feet and follows them as they walk instead of waiting for the next GPS jump.")]
        [SerializeField] private bool startRouteAtArCamera = true;
        [SerializeField] private bool useArCameraStartInEditor;
        [Tooltip("Use GPS instead while the camera is further than this from the fix (pose not aligned yet).")]
        [SerializeField] private float maximumCameraGpsGapMeters = 25f;

        [Header("Walkway matching")]
        [Tooltip("Place the user on the nearest baked walkway when the GPS fix lies beside it, within the fix's own "
                 + "error. A 10-15 m fix usually lands next to the path, and the route then opened with a sideways "
                 + "connector across the screen instead of running along the road ahead.")]
        [SerializeField] private bool matchToWalkway = true;
        [SerializeField] private float minimumMatchMeters = 2f;
        [SerializeField] private float maximumMatchMeters = 12f;

        private NavMeshPath navMeshPath;
        private Vector3 lastRoutedPosition = Vector3.positiveInfinity;
        private float nextRefreshTime;
        private B9OutdoorDestinationAnchor activeDestinationAnchor;
        private Transform activeB10Entrance;
        private double activeB10EntranceLatitude;
        private double activeB10EntranceLongitude;
        private int activeTargetIndex = -1;
        private bool targetChosenWithFix;

        public RouteState State { get; private set; } = RouteState.NoDestination;
        public B9RouteRibbonRenderer RibbonRenderer => ribbonRenderer;

        /// <summary>Where the last drawn route started (campus space).</summary>
        public Vector3 LastRouteStart { get; private set; }

        /// <summary>Compass bearing of the first ~3 m of the last drawn route (0 = North, 90 = East); NaN before one.</summary>
        public float LastRouteBearingDegrees { get; private set; } = float.NaN;
        public string SelectedRoomId => selectedRoomId;
        public string SelectedDestinationId => selectedDestinationId;
        public string SelectedDestinationName => activeDestinationAnchor != null
            ? string.IsNullOrWhiteSpace(SelectedTargetName)
                ? activeDestinationAnchor.DisplayName
                : $"{activeDestinationAnchor.DisplayName} · {SelectedTargetName}"
            : activeB10Entrance != null
                ? IsIndoorB10Destination
                    ? $"Tòa B10 · {selectedRoomId}"
                    : activeB10Entrance.name
            : IsIndoorB9Destination ? "Tòa B9" : selectedDestinationId;
        public bool HasDestination => !string.IsNullOrWhiteSpace(selectedDestinationId);

        /// <summary>
        /// Name of the gate chosen among the destination's several points (e.g. "Cổng 2"); empty for a destination
        /// with a single point.
        /// </summary>
        public string SelectedTargetName => ActiveTarget != null && ActiveTarget.Name != null
            ? ActiveTarget.Name.Trim()
            : string.Empty;

        /// <summary>Index of the chosen point among the active destination's gates; -1 for a single-point destination.</summary>
        public int ActiveTargetIndex => ActiveTarget != null ? activeTargetIndex : -1;
        public bool IsIndoorB9Destination => string.Equals(
                                                 selectedDestinationId,
                                                 "B9",
                                                 StringComparison.OrdinalIgnoreCase)
                                             && !string.IsNullOrWhiteSpace(selectedRoomId);
        public bool IsB10Destination => string.Equals(
            selectedDestinationId,
            "B10",
            StringComparison.OrdinalIgnoreCase);
        public bool IsIndoorB10Destination => IsB10Destination
                                              && !string.IsNullOrWhiteSpace(selectedRoomId);
        public Transform ActiveB10Entrance => activeB10Entrance;
        public Vector3 ActiveDestinationPosition => DestinationTransform != null
            ? DestinationTransform.position
            : Vector3.zero;
        public float RemainingDistanceMeters { get; private set; }
        public bool HasArrivedAtDestination => State == RouteState.ArrivedAtB9Entrance;
        public bool HasArrivedAtEntrance => IsIndoorB9Destination && HasArrivedAtDestination;
        public event Action<RouteState> StateChanged;

        public void ConfigureRefreshSmoothing(float minimumSeconds, float minimumDistanceMeters)
        {
            routeRefreshSeconds = Mathf.Max(0.05f, minimumSeconds);
            routeRefreshDistanceMeters = Mathf.Max(0.05f, minimumDistanceMeters);
        }

        public void Configure(
            B9BuildingDefinition buildingDefinition,
            B9OutdoorMapDefinition mapDefinition,
            B9OutdoorLocationProvider provider,
            Transform entrance,
            NavMeshSurface navMeshSurface,
            B9RouteRibbonRenderer renderer,
            string defaultRoomId)
        {
            building = buildingDefinition;
            outdoorMap = mapDefinition;
            locationProvider = provider;
            b9EntranceAnchor = entrance;
            schoolGroundNavMesh = navMeshSurface;
            ribbonRenderer = renderer;
            selectedRoomId = defaultRoomId;
            selectedDestinationId = "B9";
        }

        public void ConfigureCampusDestinations(
            B9CampusDestinationCatalog catalog,
            IReadOnlyList<B9OutdoorDestinationAnchor> anchors)
        {
            campusDestinations = catalog;
            destinationAnchors = anchors != null
                ? new List<B9OutdoorDestinationAnchor>(anchors)
                : new List<B9OutdoorDestinationAnchor>();
            ResolveActiveDestination();
        }

        public B9OutdoorMapDefinition OutdoorMap => outdoorMap;

        /// <summary>The destinations authored in Unity, before any place from the campus management system was added.</summary>
        public B9CampusDestinationCatalog AuthoredCampusDestinations =>
            authoredCampusDestinations != null ? authoredCampusDestinations : campusDestinations;

        /// <summary>
        /// Switches to <paramref name="catalog"/> (authored destinations plus places managed on the admin page) and
        /// gives each new place an anchor at its coordinates, snapped to the campus NavMesh like the authored ones.
        /// </summary>
        public void ApplyRuntimeDestinations(
            B9CampusDestinationCatalog catalog,
            IReadOnlyList<B9CampusDestinationCatalog.Destination> added)
        {
            if (catalog == null)
                return;

            if (authoredCampusDestinations == null)
                authoredCampusDestinations = campusDestinations;
            campusDestinations = catalog;
            destinationAnchors ??= new List<B9OutdoorDestinationAnchor>();
            if (added == null || outdoorMap == null)
                return;

            foreach (B9CampusDestinationCatalog.Destination destination in added)
            {
                if (destination == null || HasAnchor(destination.Id))
                    continue;

                var anchorObject = new GameObject(destination.Id + " Outdoor Destination (campus map)");
                anchorObject.transform.SetParent(transform, false);
                anchorObject.transform.position = SnappedCampusPosition(destination.Latitude, destination.Longitude);

                B9OutdoorDestinationAnchor anchor = anchorObject.AddComponent<B9OutdoorDestinationAnchor>();
                anchor.Configure(
                    destination.Id,
                    destination.DisplayName,
                    destination.Latitude,
                    destination.Longitude,
                    destination.ArrivalRadiusMeters);

                // A building with several gates: one child point per gate; the route picks the nearest.
                if (destination.HasAlternativeTargets)
                {
                    IReadOnlyList<B9CampusDestinationCatalog.TargetPoint> points = destination.TargetPoints;
                    for (int i = 0; i < points.Count; i++)
                    {
                        B9CampusDestinationCatalog.TargetPoint point = points[i];
                        var pointObject = new GameObject(string.IsNullOrWhiteSpace(point.Name)
                            ? $"Gate {i + 1}"
                            : $"Gate {i + 1} ({point.Name.Trim()})");
                        pointObject.transform.SetParent(anchorObject.transform, false);
                        pointObject.transform.position = SnappedCampusPosition(point.Latitude, point.Longitude);
                        anchor.AddTargetPoint(point.Name, point.Latitude, point.Longitude, pointObject.transform);
                    }
                }

                destinationAnchors.Add(anchor);
            }
        }

        /// <summary>The campus position of a GPS point, moved onto the campus NavMesh when one is within reach.</summary>
        private Vector3 SnappedCampusPosition(double latitude, double longitude)
        {
            Vector3 campusPosition = outdoorMap.GpsToCampus(latitude, longitude);
            if (NavMesh.SamplePosition(campusPosition, out NavMeshHit hit, RuntimeAnchorSnapMeters, NavMesh.AllAreas))
                campusPosition = hit.position;
            return campusPosition;
        }

        private bool HasAnchor(string destinationId)
        {
            foreach (B9OutdoorDestinationAnchor anchor in destinationAnchors)
            {
                if (anchor != null && string.Equals(anchor.DestinationId, destinationId, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        public void ConfigureB10Entrances(B10EntranceGroup entrances)
        {
            b10Entrances = entrances;
            if (IsB10Destination)
                ResolveActiveDestination();
        }

        private void Awake()
        {
            navMeshPath = new NavMeshPath();
            if (b10Entrances == null)
                b10Entrances = FindFirstObjectByType<B10EntranceGroup>();
            if (b10Building == null)
                b10Building = FindFirstObjectByType<B10BuildingAuthoring>(FindObjectsInactive.Include);
        }

        private void Start()
        {
            if (routeToDefaultRoomOnStart && !string.IsNullOrWhiteSpace(selectedRoomId))
            {
                SetDestinationRoom(selectedRoomId);
                return;
            }

            // The serialized room only seeds the paper trials; the app starts with no destination.
            selectedRoomId = string.Empty;
            selectedDestinationId = string.Empty;
            SetState(RouteState.NoDestination);
        }

        private void Update()
        {
            RefreshNow();
        }

        /// <summary>Immediately evaluates arrival or recalculates the outdoor route.</summary>
        public void RefreshNow()
        {
            if (!HasDestination || DestinationTransform == null)
                return;

            if (locationProvider == null || !locationProvider.HasReliableFix)
            {
                SetState(RouteState.WaitingForGps);
                return;
            }

            // Reaching any gate of the destination is arriving: switch to the gate the user is at (kept while the
            // user is still within the chosen gate's radius, so overlapping gates do not flip every frame).
            if (activeDestinationAnchor != null
                && activeDestinationAnchor.HasAlternativeTargets
                && B9OutdoorMapDefinition.DistanceMeters(
                    locationProvider.Latitude,
                    locationProvider.Longitude,
                    DestinationLatitude,
                    DestinationLongitude) > DestinationArrivalRadius)
            {
                int reached = ArrivedTargetIndex(
                    activeDestinationAnchor.TargetPoints,
                    locationProvider.Latitude,
                    locationProvider.Longitude,
                    DestinationArrivalRadius);
                if (reached >= 0)
                {
                    targetChosenWithFix = true;
                    SetActiveTarget(reached);
                }
            }

            double entranceDistance = B9OutdoorMapDefinition.DistanceMeters(
                locationProvider.Latitude,
                locationProvider.Longitude,
                DestinationLatitude,
                DestinationLongitude);
            if (entranceDistance <= DestinationArrivalRadius)
            {
                RemainingDistanceMeters = (float)entranceDistance;
                // Retries wait for nextRefreshTime too: without a drawn path a failing calculation would
                // otherwise run every frame.
                bool routeNeedsRefresh = ribbonRenderer != null
                                         && Time.unscaledTime >= nextRefreshTime
                                         && (!ribbonRenderer.HasVisiblePath
                                             || Vector3.Distance(
                                                 lastRoutedPosition,
                                                 RouteStartPosition()) >= routeRefreshDistanceMeters);
                if (routeNeedsRefresh)
                {
                    nextRefreshTime = Time.unscaledTime + routeRefreshSeconds;
                    CalculateRoute(
                        RouteState.ArrivedAtB9Entrance,
                        preserveGuidanceOnFailure: true);
                }
                else
                {
                    SetState(RouteState.ArrivedAtB9Entrance);
                }
                return;
            }

            // A failed calculation leaves no visible path; it is retried every routeRefreshSeconds,
            // not every frame (a device log showed 24 failing recalculations a second near the B9 door).
            if (Time.unscaledTime < nextRefreshTime)
                return;
            if (ribbonRenderer != null
                && ribbonRenderer.HasVisiblePath
                && Vector3.Distance(lastRoutedPosition, RouteStartPosition())
                < routeRefreshDistanceMeters)
                return;

            // A new route (start or re-route) guides to the nearest gate of a building with several.
            ChooseActiveTarget();
            nextRefreshTime = Time.unscaledTime + routeRefreshSeconds;
            CalculateRoute(
                RouteState.NavigatingToB9Entrance,
                preserveGuidanceOnFailure: false);
        }

        /// <summary>
        /// Where the route starts and how far the user has moved since the last one: the AR camera's ground point
        /// (see <see cref="startRouteAtArCamera"/>), or the GPS fix in the editor, without a camera, or while the
        /// camera is still far from the fix.
        /// </summary>
        public Vector3 RouteStartPosition()
        {
            Vector3 gps = locationProvider != null ? locationProvider.CampusPosition : Vector3.zero;
            Camera camera = ribbonRenderer != null ? ribbonRenderer.ReferenceCamera : null;
            if (!startRouteAtArCamera || camera == null)
                return gps;
#if UNITY_EDITOR
            if (!useArCameraStartInEditor)
                return gps;
#endif
            return ChooseRouteStart(gps, camera.transform.position, maximumCameraGpsGapMeters);
        }

        /// <summary>
        /// <paramref name="position"/> moved onto the nearest school-ground walkway when that is within the GPS error
        /// (clamped to <see cref="minimumMatchMeters"/>..<see cref="maximumMatchMeters"/>); unchanged otherwise or
        /// without a baked NavMesh. Only the horizontal position moves.
        /// </summary>
        public Vector3 MatchToWalkway(Vector3 position, float accuracyMeters)
        {
            if (!matchToWalkway || schoolGroundNavMesh == null || schoolGroundNavMesh.navMeshData == null)
                return position;

            float radius = WalkwayMatchRadius(accuracyMeters, minimumMatchMeters, maximumMatchMeters);
            if (!NavMesh.SamplePosition(position, out NavMeshHit hit, radius, GetSchoolGroundFilter()))
                return position;
            return ChooseMatchedPosition(position, hit.position, radius);
        }

        /// <summary>How far a fix may be pulled: its reported error, within sane bounds (unknown error uses the maximum).</summary>
        public static float WalkwayMatchRadius(float accuracyMeters, float minimumMeters, float maximumMeters)
        {
            return float.IsFinite(accuracyMeters) && accuracyMeters > 0f
                ? Mathf.Clamp(accuracyMeters, minimumMeters, maximumMeters)
                : maximumMeters;
        }

        /// <summary>The walkway point at the fix's height when it is within <paramref name="radius"/> horizontally, else the fix.</summary>
        public static Vector3 ChooseMatchedPosition(Vector3 position, Vector3 walkwayPoint, float radius)
        {
            float gap = Vector2.Distance(
                new Vector2(position.x, position.z),
                new Vector2(walkwayPoint.x, walkwayPoint.z));
            return gap <= radius ? new Vector3(walkwayPoint.x, position.y, walkwayPoint.z) : position;
        }

        /// <summary>The camera's point at the fix's height, unless it is more than <paramref name="maximumGapMeters"/> from the fix.</summary>
        public static Vector3 ChooseRouteStart(Vector3 gpsPosition, Vector3 cameraPosition, float maximumGapMeters)
        {
            var cameraGround = new Vector3(cameraPosition.x, gpsPosition.y, cameraPosition.z);
            float gap = Vector2.Distance(
                new Vector2(cameraGround.x, cameraGround.z),
                new Vector2(gpsPosition.x, gpsPosition.z));
            return gap <= maximumGapMeters ? cameraGround : gpsPosition;
        }

        public bool SetDestinationRoom(string roomId)
        {
            if (string.IsNullOrWhiteSpace(roomId))
                return false;

            string normalizedRoomId = roomId.Trim().ToUpperInvariant();
            bool isB10Room = normalizedRoomId.StartsWith("B10-", StringComparison.Ordinal);
            if (isB10Room)
            {
                if (b10Building == null)
                    b10Building = FindFirstObjectByType<B10BuildingAuthoring>(FindObjectsInactive.Include);
                if (b10Building == null || !b10Building.TryGetRoom(normalizedRoomId, out _))
                    return false;
            }
            else if (building == null || !building.TryGetRoom(normalizedRoomId, out _))
            {
                return false;
            }

            selectedRoomId = normalizedRoomId;
            selectedDestinationId = isB10Room ? "B10" : "B9";
            ResolveActiveDestination();
            BeginSelectedDestination();
            return true;
        }

        public bool SetOutdoorDestination(string destinationId)
        {
            if (campusDestinations == null
                || !campusDestinations.TryGet(destinationId, out _))
                return false;

            selectedDestinationId = destinationId.Trim().ToUpperInvariant();
            selectedRoomId = string.Empty;
            if (!ResolveActiveDestination())
                return false;

            BeginSelectedDestination();
            return true;
        }

        private void BeginSelectedDestination()
        {
            lastRoutedPosition = Vector3.positiveInfinity;
            nextRefreshTime = 0f;
            SetState(locationProvider != null && locationProvider.HasReliableFix
                ? RouteState.Calculating
                : RouteState.WaitingForGps);
            if (enabled)
                RefreshNow();
        }

        public void CancelNavigation()
        {
            selectedRoomId = string.Empty;
            selectedDestinationId = string.Empty;
            activeDestinationAnchor = null;
            activeB10Entrance = null;
            activeTargetIndex = -1;
            targetChosenWithFix = false;
            RemainingDistanceMeters = 0f;
            lastRoutedPosition = Vector3.positiveInfinity;
            nextRefreshTime = 0f;
            ribbonRenderer?.ClearPath();
            SetState(RouteState.NoDestination);
        }

        private bool CalculateRoute(
            RouteState successState,
            bool preserveGuidanceOnFailure)
        {
            navMeshPath ??= new NavMeshPath();
            Transform destination = DestinationTransform;
            if (schoolGroundNavMesh == null || schoolGroundNavMesh.navMeshData == null
                || !schoolGroundNavMesh.isActiveAndEnabled
                || destination == null || ribbonRenderer == null)
            {
                if (IsB10Destination && destination != null && ribbonRenderer != null)
                    return SetDirectB10Guide(successState, destination);
                if (!preserveGuidanceOnFailure)
                {
                    ribbonRenderer?.ClearPath();
                    SetState(RouteState.RouteUnavailable);
                }
                else
                {
                    SetState(successState);
                }
                return false;
            }

            if (successState != RouteState.ArrivedAtB9Entrance)
                SetState(RouteState.Calculating);
            Vector3 userPosition = RouteStartPosition();
            lastRoutedPosition = userPosition;
            float gpsAccuracy = locationProvider.HorizontalAccuracyMeters;
            float startSampleRadius = float.IsFinite(gpsAccuracy)
                ? Mathf.Clamp(
                    gpsAccuracy + 2f,
                    minimumStartSampleRadiusMeters,
                    maximumStartSampleRadiusMeters)
                : maximumStartSampleRadiusMeters;

            NavMeshQueryFilter schoolGroundFilter = GetSchoolGroundFilter();
            bool hasStart = NavMesh.SamplePosition(
                userPosition,
                out NavMeshHit startHit,
                startSampleRadius,
                schoolGroundFilter);
            // A door a little off the baked walkways still gets a walked route: first near the door, then to the
            // nearest walkable point further out, ending with a short straight segment to the door.
            if (!hasStart
                || (!TryPathTo(startHit.position, destination.position,
                        Mathf.Max(entranceSampleRadiusMeters, DestinationArrivalRadius + 3f), schoolGroundFilter)
                    && !TryPathTo(startHit.position, destination.position,
                        FarDestinationSampleMeters, schoolGroundFilter)))
            {
                if (IsB10Destination)
                    return SetDirectB10Guide(successState, destination);

                if (preserveGuidanceOnFailure
                    && Vector3.Distance(userPosition, destination.position) > 0.25f)
                {
                    // GPS can place the user just outside the baked NavMesh near the
                    // entrance. Keep a short final guide to the VPS scan point instead
                    // of making the route disappear while localization is pending.
                    var finalGuide = new List<Vector3>(2)
                    {
                        userPosition,
                        destination.position,
                    };
                    RemainingDistanceMeters = CalculateDistance(finalGuide);
                    ribbonRenderer.SetPath(finalGuide);
                    SetState(successState);
                    return true;
                }

                if (!preserveGuidanceOnFailure)
                {
                    // Keep the last drawn route: a single failed sample (GPS jump, edge of the baked area)
                    // should not blank the guidance; the next refresh replaces it.
                    if (ribbonRenderer == null || !ribbonRenderer.HasVisiblePath)
                        RemainingDistanceMeters = 0f;
                    SetState(RouteState.RouteUnavailable);
                }
                else
                {
                    SetState(successState);
                }
                return false;
            }

            var points = new List<Vector3>(navMeshPath.corners.Length + 2);
            if (Vector3.Distance(userPosition, startHit.position) > 0.25f)
                points.Add(userPosition);
            points.AddRange(navMeshPath.corners);
            if (Vector3.Distance(points[points.Count - 1], destination.position) > 0.25f)
                points.Add(destination.position);

            RemainingDistanceMeters = CalculateDistance(points);
            ribbonRenderer.SetPath(points);
            RecordRouteStart(points);
            SetState(successState);
            return true;
        }

        private void RecordRouteStart(IReadOnlyList<Vector3> points)
        {
            LastRouteStart = points[0];
            LastRouteBearingDegrees = InitialBearingDegrees(points, 3f);
        }

        /// <summary>Bearing from the first point to the point <paramref name="lookAheadMeters"/> along the polyline (X East, Z North).</summary>
        public static float InitialBearingDegrees(IReadOnlyList<Vector3> points, float lookAheadMeters)
        {
            if (points == null || points.Count < 2)
                return float.NaN;

            Vector3 start = points[0];
            Vector3 target = points[points.Count - 1];
            float travelled = 0f;
            for (int i = 0; i < points.Count - 1; i++)
            {
                float segment = Vector3.Distance(points[i], points[i + 1]);
                if (travelled + segment >= lookAheadMeters)
                {
                    target = Vector3.Lerp(points[i], points[i + 1], (lookAheadMeters - travelled) / Mathf.Max(segment, 1e-4f));
                    break;
                }
                travelled += segment;
            }

            float bearing = Mathf.Atan2(target.x - start.x, target.z - start.z) * Mathf.Rad2Deg;
            return Mathf.Repeat(bearing, 360f);
        }

        private bool ResolveActiveDestination()
        {
            activeDestinationAnchor = null;
            activeB10Entrance = null;
            activeTargetIndex = -1;
            targetChosenWithFix = false;

            if (IsB10Destination && TryChooseB10Entrance(out Transform entrance))
            {
                activeB10Entrance = entrance;
                if (outdoorMap != null)
                {
                    outdoorMap.CampusToGps(
                        entrance.position,
                        out activeB10EntranceLatitude,
                        out activeB10EntranceLongitude);
                }
                return true;
            }

            if (destinationAnchors != null)
            {
                for (int i = 0; i < destinationAnchors.Count; i++)
                {
                    B9OutdoorDestinationAnchor candidate = destinationAnchors[i];
                    if (candidate != null && string.Equals(
                            candidate.DestinationId,
                            selectedDestinationId,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        activeDestinationAnchor = candidate;
                        // Primary gate until a GPS fix lets the route pick the nearest one.
                        if (candidate.HasAlternativeTargets)
                            activeTargetIndex = 0;
                        return true;
                    }
                }
            }

            return IsIndoorB9Destination && b9EntranceAnchor != null;
        }

        private B9OutdoorDestinationAnchor.TargetPoint ActiveTarget =>
            activeDestinationAnchor != null
            && activeDestinationAnchor.HasAlternativeTargets
            && activeTargetIndex >= 0
            && activeTargetIndex < activeDestinationAnchor.TargetPoints.Count
            && activeDestinationAnchor.TargetPoints[activeTargetIndex] != null
            && activeDestinationAnchor.TargetPoints[activeTargetIndex].Point != null
                ? activeDestinationAnchor.TargetPoints[activeTargetIndex]
                : null;

        private Transform DestinationTransform => activeDestinationAnchor != null
            ? ActiveTarget != null ? ActiveTarget.Point : activeDestinationAnchor.transform
            : activeB10Entrance != null ? activeB10Entrance
            : IsIndoorB9Destination ? b9EntranceAnchor : null;

        private double DestinationLatitude => activeDestinationAnchor != null
            ? ActiveTarget != null ? ActiveTarget.Latitude : activeDestinationAnchor.Latitude
            : activeB10Entrance != null ? activeB10EntranceLatitude
            : outdoorMap.EntranceLatitude;

        private double DestinationLongitude => activeDestinationAnchor != null
            ? ActiveTarget != null ? ActiveTarget.Longitude : activeDestinationAnchor.Longitude
            : activeB10Entrance != null ? activeB10EntranceLongitude
            : outdoorMap.EntranceLongitude;

        /// <summary>
        /// Picks the gate of the active destination to guide to: the one with the shortest walk from the route start
        /// (NavMesh path length, straight line where no path is found). After the first choice with a GPS fix, a
        /// re-route only switches for a gate <see cref="TargetSwitchMarginMeters"/> nearer.
        /// </summary>
        private void ChooseActiveTarget()
        {
            if (activeDestinationAnchor == null || !activeDestinationAnchor.HasAlternativeTargets)
                return;

            IReadOnlyList<B9OutdoorDestinationAnchor.TargetPoint> targets = activeDestinationAnchor.TargetPoints;
            if (locationProvider == null || !locationProvider.HasReliableFix)
            {
                if (activeTargetIndex < 0 || activeTargetIndex >= targets.Count)
                    SetActiveTarget(0);
                return;
            }

            float[] distances = MeasureTargetDistances(RouteStartPosition(), targets);
            int chosen = ChooseTargetIndex(
                distances,
                targetChosenWithFix ? activeTargetIndex : -1,
                TargetSwitchMarginMeters);
            targetChosenWithFix = true;
            SetActiveTarget(chosen);
        }

        private void SetActiveTarget(int index)
        {
            if (index == activeTargetIndex)
                return;

            activeTargetIndex = index;
            // Another gate: the drawn route no longer leads to the target, so the next refresh redraws it.
            lastRoutedPosition = Vector3.positiveInfinity;
            nextRefreshTime = 0f;
        }

        private float[] MeasureTargetDistances(
            Vector3 start,
            IReadOnlyList<B9OutdoorDestinationAnchor.TargetPoint> targets)
        {
            var distances = new float[targets.Count];
            bool hasNavMesh = schoolGroundNavMesh != null
                              && schoolGroundNavMesh.navMeshData != null
                              && schoolGroundNavMesh.isActiveAndEnabled;
            NavMeshQueryFilter filter = GetSchoolGroundFilter();
            NavMeshHit startHit = default;
            bool hasSampledStart = hasNavMesh && NavMesh.SamplePosition(
                start,
                out startHit,
                maximumStartSampleRadiusMeters,
                filter);
            var candidatePath = hasSampledStart ? new NavMeshPath() : null;

            for (int i = 0; i < targets.Count; i++)
            {
                Transform point = targets[i] != null ? targets[i].Point : null;
                if (point == null)
                {
                    distances[i] = float.PositiveInfinity;
                    continue;
                }

                distances[i] = UnreachablePenaltyMeters + Vector2.Distance(
                    new Vector2(start.x, start.z),
                    new Vector2(point.position.x, point.position.z));
                if (hasSampledStart
                    && NavMesh.SamplePosition(point.position, out NavMeshHit endHit, entranceSampleRadiusMeters, filter)
                    && NavMesh.CalculatePath(startHit.position, endHit.position, filter, candidatePath)
                    && candidatePath.status == NavMeshPathStatus.PathComplete
                    && candidatePath.corners != null
                    && candidatePath.corners.Length >= 2)
                {
                    distances[i] = CalculateDistance(candidatePath.corners);
                }
            }

            return distances;
        }

        /// <summary>
        /// Index of the smallest distance. With a valid <paramref name="currentIndex"/>, it is kept unless another
        /// point is more than <paramref name="switchMarginMeters"/> nearer. Non-finite distances count as unreachable;
        /// when none is finite the current point (or the first) is kept.
        /// </summary>
        public static int ChooseTargetIndex(
            IReadOnlyList<float> distances,
            int currentIndex,
            float switchMarginMeters)
        {
            if (distances == null || distances.Count == 0)
                return -1;

            bool hasCurrent = currentIndex >= 0 && currentIndex < distances.Count;
            int best = -1;
            float bestDistance = float.PositiveInfinity;
            for (int i = 0; i < distances.Count; i++)
            {
                float distance = distances[i];
                if (float.IsFinite(distance) && distance < bestDistance)
                {
                    bestDistance = distance;
                    best = i;
                }
            }

            if (best < 0)
                return hasCurrent ? currentIndex : 0;
            if (hasCurrent
                && float.IsFinite(distances[currentIndex])
                && distances[currentIndex] - bestDistance <= Mathf.Max(0f, switchMarginMeters))
                return currentIndex;
            return best;
        }

        /// <summary>The nearest point within <paramref name="arrivalRadiusMeters"/> of the GPS position; -1 when none is.</summary>
        public static int ArrivedTargetIndex(
            IReadOnlyList<B9OutdoorDestinationAnchor.TargetPoint> targets,
            double latitude,
            double longitude,
            float arrivalRadiusMeters)
        {
            if (targets == null)
                return -1;

            int reached = -1;
            double nearest = double.PositiveInfinity;
            for (int i = 0; i < targets.Count; i++)
            {
                B9OutdoorDestinationAnchor.TargetPoint target = targets[i];
                if (target == null || target.Point == null)
                    continue;
                double distance = B9OutdoorMapDefinition.DistanceMeters(
                    latitude, longitude, target.Latitude, target.Longitude);
                if (distance <= arrivalRadiusMeters && distance < nearest)
                {
                    nearest = distance;
                    reached = i;
                }
            }

            return reached;
        }

        private float DestinationArrivalRadius => activeDestinationAnchor != null
            ? activeDestinationAnchor.ArrivalRadiusMeters
            : activeB10Entrance != null && b10Entrances != null
                ? b10Entrances.ArrivalRadiusMeters
            : outdoorMap.ArrivalRadiusMeters;

        private bool TryChooseB10Entrance(out Transform entrance)
        {
            entrance = null;
            if (b10Entrances == null
                || !b10Entrances.ValidateConfiguration(out _))
                return false;

            Vector3 start = locationProvider != null
                ? RouteStartPosition()
                : b10Entrances.Entrances[0].position;
            float bestDistance = float.PositiveInfinity;
            var candidatePath = new NavMeshPath();
            NavMeshQueryFilter schoolGroundFilter = GetSchoolGroundFilter();
            bool hasSampledStart = NavMesh.SamplePosition(
                start,
                out NavMeshHit startHit,
                maximumStartSampleRadiusMeters,
                schoolGroundFilter);

            for (int i = 0; i < b10Entrances.Entrances.Count; i++)
            {
                Transform candidate = b10Entrances.Entrances[i];
                float distance = UnreachablePenaltyMeters + Vector3.Distance(start, candidate.position);
                if (hasSampledStart
                    && NavMesh.SamplePosition(
                        candidate.position,
                        out NavMeshHit endHit,
                        entranceSampleRadiusMeters,
                        schoolGroundFilter)
                    && NavMesh.CalculatePath(
                        startHit.position,
                        endHit.position,
                        schoolGroundFilter,
                        candidatePath)
                    && candidatePath.status == NavMeshPathStatus.PathComplete
                    && candidatePath.corners != null
                    && candidatePath.corners.Length >= 2)
                {
                    distance = CalculateDistance(candidatePath.corners);
                }

                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    entrance = candidate;
                }
            }

            return entrance != null;
        }

        /// <summary>Complete NavMesh path (into <see cref="navMeshPath"/>) from a walkable start to the walkable point nearest the target.</summary>
        private bool TryPathTo(Vector3 walkableStart, Vector3 target, float targetSampleRadius, NavMeshQueryFilter filter)
        {
            return NavMesh.SamplePosition(target, out NavMeshHit endHit, targetSampleRadius, filter)
                   && NavMesh.CalculatePath(walkableStart, endHit.position, filter, navMeshPath)
                   && navMeshPath.status == NavMeshPathStatus.PathComplete
                   && navMeshPath.corners != null
                   && navMeshPath.corners.Length >= 2;
        }

        private bool SetDirectB10Guide(RouteState successState, Transform destination)
        {
            var directGuide = new List<Vector3>(2)
            {
                RouteStartPosition(),
                destination.position,
            };
            RemainingDistanceMeters = CalculateDistance(directGuide);
            ribbonRenderer.SetPath(directGuide);
            SetState(successState);
            return true;
        }

        private NavMeshQueryFilter GetSchoolGroundFilter()
        {
            return new NavMeshQueryFilter
            {
                agentTypeID = schoolGroundNavMesh != null
                    ? schoolGroundNavMesh.agentTypeID
                    : 0,
                areaMask = NavMesh.AllAreas,
            };
        }

        private static float CalculateDistance(IReadOnlyList<Vector3> points)
        {
            float result = 0f;
            for (int i = 0; i < points.Count - 1; i++)
                result += Vector3.Distance(points[i], points[i + 1]);
            return result;
        }

        private void SetState(RouteState value)
        {
            if (State == value)
                return;
            State = value;
            StateChanged?.Invoke(value);
        }
    }
}
