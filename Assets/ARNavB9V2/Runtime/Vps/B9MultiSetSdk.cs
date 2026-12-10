using System;
using System.Globalization;
using System.Reflection;
using UnityEngine;

namespace ARNavB9V2.Vps
{
    /// <summary>
    /// Reads and writes MultiSet's localization component through reflection (the SDK has no public interface
    /// for these values). Works on any object, so it can be tested without the SDK.
    /// Member names follow SingleFrameLocalizationManager 1.9.2; aliases cover other SDK builds.
    /// </summary>
    public static class B9MultiSetSdk
    {
        public const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>
        /// PlayerPrefs key under which MultiSet 1.9.2 keeps its sign-in token. When neither memory nor this key holds a
        /// token, the SDK's HTTP client calls SceneManager.LoadSceneAsync(0) to "retry", which in the app reloads the
        /// whole shell (build index 0 is AppShell). So no MultiSet request may start before this key is filled.
        /// </summary>
        public const string AccessTokenKey = "MultiSet.AccessToken";

        public static bool HasStoredAccessToken(string storedToken) => !string.IsNullOrWhiteSpace(storedToken);

        public static bool HasStoredAccessToken() => HasStoredAccessToken(PlayerPrefs.GetString(AccessTokenKey, string.Empty));

        /// <summary>
        /// Asks MultiSet's SDK manager (any object with a public AuthenticateMultiSetSDK()) to sign in again.
        /// False when there is no such method or it threw.
        /// </summary>
        public static bool RequestAuthentication(object sdkManager)
        {
            MethodInfo method = sdkManager?.GetType().GetMethod("AuthenticateMultiSetSDK", Flags, null, Type.EmptyTypes, null);
            if (method == null)
                return false;
            try
            {
                method.Invoke(sdkManager, null);
                return true;
            }
            catch (TargetInvocationException)
            {
                return false;
            }
        }

        /// <summary>The MultisetSdkManager component under <paramref name="root"/>, or null.</summary>
        public static Component FindSdkManager(GameObject root)
        {
            if (root == null)
                return null;
            foreach (MonoBehaviour behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour != null && behaviour.GetType().Name == "MultisetSdkManager")
                    return behaviour;
            }
            return null;
        }

        /// <summary>Where the SDK keeps its last query result. 1.9.2: "bestResult" (LocalizationResult: confidence, response).</summary>
        public static readonly string[] ResultMembers =
        {
            "bestResult",
            "lastLocalizationResult",
            "localizationResult",
            "lastResponse",
            "response",
        };

        public static readonly string[] ConfidenceMembers =
        {
            "confidence",
            "Confidence",
            "localizationConfidence",
            "lastConfidence",
        };

        /// <summary>
        /// Confidence of the last pose, 0-1 (a 0-100 value is scaled). Looked up on the component first,
        /// then on its last result.
        /// </summary>
        public static bool TryReadConfidence(object manager, out float confidence)
        {
            if (!TryReadFloat(manager, out confidence, ConfidenceMembers))
            {
                confidence = 0f;
                return false;
            }

            if (confidence > 1f)
                confidence *= 0.01f;
            confidence = Mathf.Clamp01(confidence);
            return true;
        }

        /// <summary>
        /// Turns on the SDK's confidence check and sets its floor, so weaker poses count as failed attempts.
        /// False when the component lacks either field (another SDK build).
        /// </summary>
        public static bool ApplyConfidenceFloor(object manager, float floor)
        {
            bool checkEnabled = TrySet(manager, "confidenceCheck", true);
            bool floorSet = TrySet(manager, "_confidenceThreshold", floor);
            return checkEnabled && floorSet;
        }

        /// <summary>MultiSet's advice: discard a pose below the floor. A pose without a reported confidence passes.</summary>
        public static bool PassesConfidenceFloor(bool confidenceAvailable, float confidence, float floor)
        {
            return !confidenceAvailable || confidence >= floor;
        }

        /// <summary>
        /// The query settings as one CSV cell ("vps_manager=…;vps_conf_min=0.70;…"): no commas.
        /// Hint and multi-frame are not used with SDK 1.9.2 (see the VPS controller).
        /// </summary>
        public static string ConfigLabel(object manager, float floor, bool floorApplied)
        {
            string name = manager != null ? manager.GetType().Name : "none";
            object attempts = ReadMember(manager, "_requestAttempts");
            return "vps_manager=" + name
                   + ";vps_conf_min=" + floor.ToString("0.00", CultureInfo.InvariantCulture)
                   + ";vps_conf_gate_sdk=" + (floorApplied ? "1" : "0")
                   + ";vps_request_attempts=" + (attempts != null ? Convert.ToString(attempts, CultureInfo.InvariantCulture) : "na")
                   + ";vps_hint=none;vps_multi_frame=0";
        }

        public static bool TryReadFloat(object manager, out float value, params string[] memberNames)
        {
            object raw = ReadMember(manager, memberNames);
            if (raw == null)
                raw = ReadMember(ReadMember(manager, ResultMembers), memberNames);

            try
            {
                if (raw != null)
                {
                    value = Convert.ToSingle(raw, CultureInfo.InvariantCulture);
                    return float.IsFinite(value);
                }
            }
            catch
            {
                // Optional SDK metadata can have a vendor-specific representation.
            }

            value = 0f;
            return false;
        }

        public static bool TryReadString(object manager, out string value, params string[] memberNames)
        {
            value = ReadMember(manager, memberNames)?.ToString();
            if (!string.IsNullOrWhiteSpace(value))
                return true;
            value = ReadMember(ReadMember(manager, ResultMembers), memberNames)?.ToString();
            return !string.IsNullOrWhiteSpace(value);
        }

        /// <summary>Value of the first field or readable property found among <paramref name="memberNames"/>.</summary>
        public static object ReadMember(object source, params string[] memberNames)
        {
            if (source == null)
                return null;
            Type type = source.GetType();
            for (int i = 0; i < memberNames.Length; i++)
            {
                try
                {
                    FieldInfo field = type.GetField(memberNames[i], Flags);
                    if (field != null)
                        return field.GetValue(source);
                    PropertyInfo property = type.GetProperty(memberNames[i], Flags);
                    if (property != null && property.CanRead)
                        return property.GetValue(source);
                }
                catch
                {
                    // Continue through aliases when an SDK property getter is unavailable.
                }
            }
            return null;
        }

        /// <summary>Writes a field or property when its type accepts <paramref name="value"/> (null clears a reference).</summary>
        public static bool TrySet(object target, string memberName, object value)
        {
            if (target == null)
                return false;

            Type type = target.GetType();
            FieldInfo field = type.GetField(memberName, Flags);
            if (field != null && value != null && field.FieldType.IsInstanceOfType(value))
            {
                field.SetValue(target, value);
                return true;
            }
            if (field != null && value == null)
            {
                field.SetValue(target, null);
                return true;
            }

            PropertyInfo property = type.GetProperty(memberName, Flags);
            if (property != null && property.CanWrite
                && value != null && property.PropertyType.IsInstanceOfType(value))
            {
                property.SetValue(target, value);
                return true;
            }
            return false;
        }
    }
}
