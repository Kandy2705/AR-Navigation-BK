using System;
using Game.Foundation.Net;
using UnityEngine;

namespace Game.Features.Telemetry
{
    /// <summary>The ErrorReportRequest of POST /error-logs built from one console message.</summary>
    public static class ErrorReport
    {
        public const string Endpoint = AppConst.BASE_API + "/error-logs";
        public const string EndpointPath = "/error-logs";
        public const string LogPrefix = "[ErrorReporter]";

        public const int MaxMessageLength = 1000;
        public const int MaxDetailLength = 8000;
        public const int MaxContextLength = 200;
        public const int MaxVersionLength = 50;

        /// <summary>Exceptions, errors and failed assertions are reported; warnings and logs are not.</summary>
        public static bool IsReported(LogType type)
        {
            return type == LogType.Exception || type == LogType.Error || type == LogType.Assert;
        }

        /// <summary>An uncaught exception is "Fatal" (the frame's work was aborted); errors and assertions are "Error".</summary>
        public static string LevelOf(LogType type)
        {
            return type == LogType.Exception ? "Fatal" : type == LogType.Warning ? "Warning" : "Error";
        }

        /// <summary>
        /// True for messages the reporter caused itself (its own request failing, or an HTTP helper logging that
        /// failure with the URL), so a broken error endpoint never feeds reports back into itself.
        /// </summary>
        public static bool IsOwnFailure(string message)
        {
            return !string.IsNullOrEmpty(message)
                   && (message.StartsWith(LogPrefix, StringComparison.Ordinal)
                       || message.IndexOf(EndpointPath, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        public static string ToJson(LogType type, string message, string stackTrace, string context, string platform, string appVersion)
        {
            string text = string.IsNullOrWhiteSpace(message) ? "(empty message)" : message.Trim();
            string detail = string.IsNullOrWhiteSpace(stackTrace) ? null : stackTrace.Trim();
            return new JsonBody()
                .Add("level", LevelOf(type))
                .Add("message", text, MaxMessageLength)
                .Add("detail", detail, MaxDetailLength)
                .Add("context", string.IsNullOrWhiteSpace(context) ? null : context.Trim(), MaxContextLength)
                .Add("platform", platform)
                .Add("appVersion", string.IsNullOrWhiteSpace(appVersion) ? null : appVersion.Trim(), MaxVersionLength)
                .ToString();
        }

        /// <summary>"AppShell/Login": the active scene and the app page on top of the history.</summary>
        public static string Context(string sceneName, string pageName)
        {
            if (string.IsNullOrEmpty(pageName))
            {
                return sceneName ?? string.Empty;
            }

            return string.IsNullOrEmpty(sceneName) ? pageName : sceneName + "/" + pageName;
        }
    }
}
