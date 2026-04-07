using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using MCPForUnity.Editor.Helpers;
using MCPForUnity.Runtime.Helpers;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MCPForUnity.Editor.Tools
{
    /// <summary>
    /// Captures the final composed Game View in Play Mode, including Screen Space Overlay UI.
    /// This is more reliable for HUD verification than camera-only screenshot fallbacks.
    /// </summary>
    [McpForUnityTool("capture_game_view", Description = "Capture the final Unity Game View in Play Mode, including Screen Space Overlay UI. Saves a PNG to Assets/Screenshots and returns the saved path.")]
    public static class CaptureGameView
    {
        private const double CaptureTimeoutSeconds = 10d;
        private static readonly BindingFlags InstanceFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        private static readonly BindingFlags StaticFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        private static readonly Assembly EditorAssembly = typeof(EditorWindow).Assembly;
        private static readonly Type GameViewType = EditorAssembly.GetType("UnityEditor.GameView");
        private static readonly Type PlayModeViewType = EditorAssembly.GetType("UnityEditor.PlayModeView");
        private static readonly Type GUIViewType = EditorAssembly.GetType("UnityEditor.GUIView");

        public sealed class Parameters
        {
            [ToolParameter("Optional output file name. PNG is added automatically if omitted.", Required = false)]
            public string FileName { get; set; }

            [ToolParameter("Optional screenshot supersize multiplier. Defaults to 1.", Required = false, DefaultValue = "1")]
            public int? SuperSize { get; set; }

            [ToolParameter("Optional Game View target width in pixels. When provided with height, capture_game_view will temporarily resize the Play Mode view before capture.", Required = false)]
            public int? Width { get; set; }

            [ToolParameter("Optional Game View target height in pixels. When provided with width, capture_game_view will temporarily resize the Play Mode view before capture.", Required = false)]
            public int? Height { get; set; }
        }

        public static async Task<object> HandleCommand(JObject @params)
        {
            if (!EditorApplication.isPlaying)
            {
                return new ErrorResponse("capture_game_view requires Play Mode so it can capture the final composed Game View, including overlay UI.");
            }

            string fileName = ParamCoercion.CoerceString(@params?["fileName"] ?? @params?["file_name"] ?? @params?["FileName"], null);
            int superSize = Mathf.Clamp(
                ParamCoercion.CoerceInt(@params?["superSize"] ?? @params?["super_size"] ?? @params?["SuperSize"], 1),
                1,
                4);
            int requestedWidth = Mathf.Max(0, ParamCoercion.CoerceInt(@params?["width"] ?? @params?["Width"], 0));
            int requestedHeight = Mathf.Max(0, ParamCoercion.CoerceInt(@params?["height"] ?? @params?["Height"], 0));

            string fullPath = BuildUniqueScreenshotPath(fileName);
            string assetsRelativePath = ToAssetsRelativePath(fullPath);
            var strategyFailures = new List<string>();
            EditorWindow gameView = FindPrimaryGameView();
            Vector2? originalTargetSize = null;

            try
            {
                if (gameView != null && requestedWidth > 0 && requestedHeight > 0)
                {
                    originalTargetSize = GetGameViewTargetSize(gameView);
                    bool resized = SetGameViewTargetSize(gameView, new Vector2(requestedWidth, requestedHeight), out string resizeFailure);
                    if (!resized && !string.IsNullOrWhiteSpace(resizeFailure))
                    {
                        strategyFailures.Add(resizeFailure);
                    }
                }

                object visibleCapture = TryCaptureVisibleGameView(gameView, fileName, superSize, out string visibleFailure);
                if (visibleCapture != null)
                {
                    return visibleCapture;
                }

                if (!string.IsNullOrWhiteSpace(visibleFailure))
                {
                    strategyFailures.Add(visibleFailure);
                }

                object renderTextureCapture = TryCapturePlayModeRenderTarget(gameView, fileName, superSize, out string renderTextureFailure);
                if (renderTextureCapture != null)
                {
                    return renderTextureCapture;
                }

                if (!string.IsNullOrWhiteSpace(renderTextureFailure))
                {
                    strategyFailures.Add(renderTextureFailure);
                }

                ScreenCapture.CaptureScreenshot(assetsRelativePath, superSize);
                object deferredCapture = await WaitForScreenshotFileAsync(fullPath, assetsRelativePath, superSize, CaptureTimeoutSeconds);
                if (deferredCapture != null)
                {
                    return deferredCapture;
                }

                strategyFailures.Add("ScreenCapture.CaptureScreenshot did not produce a file before timeout.");
                return CaptureFallback(fileName, superSize, string.Join(" | ", strategyFailures.Where(reason => !string.IsNullOrWhiteSpace(reason))));
            }
            catch (Exception ex)
            {
                strategyFailures.Add("Error capturing Game View screenshot: " + ex.Message);
                return CaptureFallback(fileName, superSize, string.Join(" | ", strategyFailures.Where(reason => !string.IsNullOrWhiteSpace(reason))));
            }
            finally
            {
                if (gameView != null && originalTargetSize.HasValue)
                {
                    SetGameViewTargetSize(gameView, originalTargetSize.Value, out _);
                }
            }
        }

        private static object TryCaptureVisibleGameView(EditorWindow existingGameView, string fileName, int superSize, out string failureReason)
        {
            failureReason = null;

            try
            {
                EditorWindow gameView = existingGameView ?? FindPrimaryGameView();
                if (gameView == null || GUIViewType == null)
                {
                    failureReason = "No visible GameView window was found.";
                    return null;
                }

                FocusGameView(gameView);

                PropertyInfo screenPositionProperty = GetPropertyRecursive(GUIViewType, "screenPosition");
                PropertyInfo targetInViewProperty = GetPropertyRecursive(gameView.GetType(), "targetInView");
                PropertyInfo targetRenderSizeProperty = GetPropertyRecursive(gameView.GetType(), "targetRenderSize")
                    ?? GetPropertyRecursive(gameView.GetType(), "targetSize");

                if (screenPositionProperty == null || targetInViewProperty == null)
                {
                    failureReason = "GameView reflection metadata for screen capture is incomplete.";
                    return null;
                }

                Rect screenPosition = (Rect)screenPositionProperty.GetValue(gameView, null);
                Rect targetInView = (Rect)targetInViewProperty.GetValue(gameView, null);
                Vector2 renderSize = targetRenderSizeProperty != null
                    ? (Vector2)targetRenderSizeProperty.GetValue(gameView, null)
                    : targetInView.size;

                if (screenPosition.width <= 0f || screenPosition.height <= 0f || targetInView.width <= 0f || targetInView.height <= 0f)
                {
                    failureReason = $"GameView has invalid rects. screenPosition={screenPosition}, targetInView={targetInView}.";
                    return null;
                }

                float scaleX = renderSize.x > 0f && targetInView.width > 0f
                    ? renderSize.x / targetInView.width
                    : EditorGUIUtility.pixelsPerPoint;
                float scaleY = renderSize.y > 0f && targetInView.height > 0f
                    ? renderSize.y / targetInView.height
                    : EditorGUIUtility.pixelsPerPoint;

                int width = Mathf.Max(1, Mathf.RoundToInt(Mathf.Max(renderSize.x, targetInView.width * scaleX)));
                int height = Mathf.Max(1, Mathf.RoundToInt(Mathf.Max(renderSize.y, targetInView.height * scaleY)));
                Vector2 captureOrigin = new Vector2(
                    Mathf.Round((screenPosition.x + targetInView.x) * scaleX),
                    Mathf.Round((screenPosition.y + targetInView.y) * scaleY));

                Color[] pixels = InternalEditorUtility.ReadScreenPixel(captureOrigin, width, height);
                if (pixels == null || pixels.Length != width * height)
                {
                    failureReason = $"ReadScreenPixel returned {(pixels == null ? "null" : pixels.Length + " pixels")} for {width}x{height}.";
                    return null;
                }

                Texture2D texture = CreateTextureFromColors(pixels, width, height);
                try
                {
                    string fullPath = BuildUniqueScreenshotPath(fileName);
                    WriteTexture(texture, fullPath);

                    return new SuccessResponse(
                        "Captured Game View from the editor surface.",
                        new
                        {
                            path = ToAssetsRelativePath(fullPath),
                            fullPath,
                            width = texture.width,
                            height = texture.height,
                            superSize = 1,
                            source = "InternalEditorUtility.ReadScreenPixel"
                        });
                }
                finally
                {
                    Object.DestroyImmediate(texture);
                }
            }
            catch (Exception ex)
            {
                failureReason = "Visible GameView capture failed: " + ex.Message;
                return null;
            }
        }

        private static object TryCapturePlayModeRenderTarget(EditorWindow existingGameView, string fileName, int superSize, out string failureReason)
        {
            failureReason = null;

            try
            {
                EditorWindow gameView = existingGameView ?? FindPrimaryGameView();
                if (gameView == null)
                {
                    failureReason = "No PlayModeView instance was found for render target capture.";
                    return null;
                }

                FieldInfo targetTextureField = GetFieldRecursive(gameView.GetType(), "m_TargetTexture")
                    ?? GetFieldRecursive(gameView.GetType(), "m_RenderTexture");
                RenderTexture renderTexture = targetTextureField?.GetValue(gameView) as RenderTexture;

                if (renderTexture == null)
                {
                    MethodInfo renderViewMethod = GetMethodRecursive(gameView.GetType(), "RenderView", typeof(Vector2), typeof(bool));
                    if (renderViewMethod != null)
                    {
                        renderTexture = renderViewMethod.Invoke(gameView, new object[] { Vector2.zero, false }) as RenderTexture;
                    }
                }

                if (renderTexture == null)
                {
                    failureReason = "PlayModeView render target was null.";
                    return null;
                }

                Texture2D texture = ReadRenderTexture(renderTexture, superSize);
                if (texture == null)
                {
                    failureReason = "Failed to read pixels from PlayModeView render target.";
                    return null;
                }

                try
                {
                    string fullPath = BuildUniqueScreenshotPath(fileName);
                    WriteTexture(texture, fullPath);

                    return new SuccessResponse(
                        "Captured Game View from PlayModeView render target.",
                        new
                        {
                            path = ToAssetsRelativePath(fullPath),
                            fullPath,
                            width = texture.width,
                            height = texture.height,
                            superSize = Mathf.Max(1, superSize),
                            source = "PlayModeView.RenderTexture"
                        });
                }
                finally
                {
                    Object.DestroyImmediate(texture);
                }
            }
            catch (Exception ex)
            {
                failureReason = "PlayModeView render target capture failed: " + ex.Message;
                return null;
            }
        }

        private static object CaptureFallback(string fileName, int superSize, string reason)
        {
            try
            {
                Texture2D texture = null;
                try
                {
                    texture = ScreenCapture.CaptureScreenshotAsTexture(superSize);
                }
                catch
                {
                    texture = null;
                }

                if (texture != null)
                {
                    string fullPath = BuildUniqueScreenshotPath(fileName);
                    File.WriteAllBytes(fullPath, texture.EncodeToPNG());
                    AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                    return new SuccessResponse(
                        "Captured screenshot using texture fallback.",
                        new
                        {
                            path = ToAssetsRelativePath(fullPath),
                            fullPath,
                            width = texture.width,
                            height = texture.height,
                            superSize,
                            source = "ScreenCapture.CaptureScreenshotAsTexture",
                            fallbackReason = reason
                        });
                }

                ScreenshotCaptureResult result = ScreenshotUtility.CaptureToAssetsFolder(fileName, superSize, ensureUniqueFileName: true);
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                return new SuccessResponse(
                    "Captured screenshot using fallback path.",
                    new
                    {
                        path = result.AssetsRelativePath,
                        fullPath = result.FullPath,
                        width = (int?)null,
                        height = (int?)null,
                        superSize = result.SuperSize,
                        source = "ScreenshotUtility.CaptureToAssetsFolder",
                        fallbackReason = reason
                    });
            }
            catch (Exception fallbackEx)
            {
                return new ErrorResponse($"{reason} Fallback capture also failed: {fallbackEx.Message}");
            }
            finally
            {
                // ScreenCapture returns a Texture2D we own and should release if it existed.
                // The local variable is scoped in the try block, so destroy any leaked texture via
                // Unity's delayed unload on the next AssetDatabase refresh if needed.
                UnityEngine.Resources.UnloadUnusedAssets();
            }
        }

        private static Task<object> WaitForScreenshotFileAsync(string fullPath, string assetsRelativePath, int superSize, double timeoutSeconds)
        {
            var tcs = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            double startedAt = EditorApplication.timeSinceStartup;

            void Poll()
            {
                try
                {
                    if (File.Exists(fullPath))
                    {
                        long length = 0;
                        try
                        {
                            length = new FileInfo(fullPath).Length;
                        }
                        catch
                        {
                            length = 0;
                        }

                        if (length > 0)
                        {
                            EditorApplication.update -= Poll;
                            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                            tcs.TrySetResult(new SuccessResponse(
                                "Captured Game View screenshot.",
                                new
                                {
                                    path = assetsRelativePath,
                                    fullPath,
                                    width = (int?)null,
                                    height = (int?)null,
                                    superSize,
                                    source = "ScreenCapture.CaptureScreenshot"
                                }));
                            return;
                        }
                    }

                    if (EditorApplication.timeSinceStartup - startedAt >= timeoutSeconds)
                    {
                        EditorApplication.update -= Poll;
                        tcs.TrySetResult(null);
                    }
                }
                catch (Exception ex)
                {
                    EditorApplication.update -= Poll;
                    tcs.TrySetException(ex);
                }
            }

            EditorApplication.update += Poll;
            return tcs.Task;
        }

        private static EditorWindow FindPrimaryGameView()
        {
            MethodInfo getMainPlayModeView = PlayModeViewType?.GetMethod("GetMainPlayModeView", StaticFlags);
            if (getMainPlayModeView?.Invoke(null, null) is EditorWindow mainPlayModeView)
            {
                return mainPlayModeView;
            }

            MethodInfo getLastFocusedPlayModeView = PlayModeViewType?.GetMethod("GetLastFocusedPlayModeView", StaticFlags);
            if (getLastFocusedPlayModeView?.Invoke(null, null) is EditorWindow lastFocusedPlayModeView)
            {
                return lastFocusedPlayModeView;
            }

            if (GameViewType == null)
            {
                return null;
            }

            return UnityEngine.Resources.FindObjectsOfTypeAll(GameViewType)
                .OfType<EditorWindow>()
                .FirstOrDefault();
        }

        private static Vector2? GetGameViewTargetSize(EditorWindow gameView)
        {
            if (gameView == null)
            {
                return null;
            }

            PropertyInfo property = GetPropertyRecursive(gameView.GetType(), "targetSize");
            if (property == null)
            {
                return null;
            }

            try
            {
                return (Vector2)property.GetValue(gameView, null);
            }
            catch
            {
                return null;
            }
        }

        private static bool SetGameViewTargetSize(EditorWindow gameView, Vector2 targetSize, out string failureReason)
        {
            failureReason = null;
            if (gameView == null || targetSize.x <= 0f || targetSize.y <= 0f)
            {
                return false;
            }

            try
            {
                MethodInfo setPlayModeViewSizeMethod = GetMethodRecursive(gameView.GetType(), "SetPlayModeViewSize", typeof(Vector2));
                if (setPlayModeViewSizeMethod != null)
                {
                    setPlayModeViewSizeMethod.Invoke(gameView, new object[] { targetSize });
                }
                else
                {
                    PropertyInfo targetSizeProperty = GetPropertyRecursive(gameView.GetType(), "targetSize");
                    if (targetSizeProperty?.CanWrite == true)
                    {
                        targetSizeProperty.SetValue(gameView, targetSize, null);
                    }
                    else
                    {
                        failureReason = "GameView target size reflection hooks were not found.";
                        return false;
                    }
                }

                gameView.Repaint();
                EditorApplication.QueuePlayerLoopUpdate();
                WaitForGameViewSize(gameView, targetSize, 2d);
                return true;
            }
            catch (Exception ex)
            {
                failureReason = "Failed to resize GameView before capture: " + ex.Message;
                return false;
            }
        }

        private static void WaitForGameViewSize(EditorWindow gameView, Vector2 targetSize, double timeoutSeconds)
        {
            double startedAt = EditorApplication.timeSinceStartup;
            while (EditorApplication.timeSinceStartup - startedAt < timeoutSeconds)
            {
                Vector2? currentSize = GetGameViewTargetSize(gameView);
                if (currentSize.HasValue
                    && Mathf.Abs(currentSize.Value.x - targetSize.x) <= 1f
                    && Mathf.Abs(currentSize.Value.y - targetSize.y) <= 1f)
                {
                    return;
                }
            }
        }

        private static void FocusGameView(EditorWindow gameView)
        {
            if (gameView == null)
            {
                return;
            }

            try
            {
                gameView.Focus();
                gameView.Repaint();
                InternalEditorUtility.OnGameViewFocus(true);
                EditorApplication.QueuePlayerLoopUpdate();
            }
            catch
            {
                // Best-effort only. Capture paths can still work without explicit focus.
            }
        }

        private static Texture2D CreateTextureFromColors(IReadOnlyList<Color> pixels, int width, int height)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            texture.SetPixels(pixels.ToArray());
            texture.Apply(false, false);
            return texture;
        }

        private static Texture2D ReadRenderTexture(RenderTexture source, int superSize)
        {
            if (source == null)
            {
                return null;
            }

            int width = Mathf.Max(1, source.width);
            int height = Mathf.Max(1, source.height);
            RenderTexture scaledTarget = null;
            RenderTexture readTarget = source;

            if (superSize > 1)
            {
                scaledTarget = RenderTexture.GetTemporary(width * superSize, height * superSize, 0, source.format);
                Graphics.Blit(source, scaledTarget);
                readTarget = scaledTarget;
            }

            RenderTexture previous = RenderTexture.active;
            try
            {
                RenderTexture.active = readTarget;
                var texture = new Texture2D(readTarget.width, readTarget.height, TextureFormat.RGBA32, false);
                texture.ReadPixels(new Rect(0f, 0f, readTarget.width, readTarget.height), 0, 0);
                texture.Apply(false, false);
                FlipTextureVertically(texture);
                return texture;
            }
            finally
            {
                RenderTexture.active = previous;
                if (scaledTarget != null)
                {
                    RenderTexture.ReleaseTemporary(scaledTarget);
                }
            }
        }

        private static void WriteTexture(Texture2D texture, string fullPath)
        {
            File.WriteAllBytes(fullPath, texture.EncodeToPNG());
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        }

        private static void FlipTextureVertically(Texture2D texture)
        {
            if (texture == null)
            {
                return;
            }

            int width = texture.width;
            int height = texture.height;
            Color[] original = texture.GetPixels();
            Color[] flipped = new Color[original.Length];

            for (int y = 0; y < height; y++)
            {
                int sourceRow = y * width;
                int targetRow = (height - 1 - y) * width;
                Array.Copy(original, sourceRow, flipped, targetRow, width);
            }

            texture.SetPixels(flipped);
            texture.Apply(false, false);
        }

        private static FieldInfo GetFieldRecursive(Type type, string name)
        {
            while (type != null)
            {
                FieldInfo field = type.GetField(name, InstanceFlags);
                if (field != null)
                {
                    return field;
                }

                type = type.BaseType;
            }

            return null;
        }

        private static PropertyInfo GetPropertyRecursive(Type type, string name)
        {
            while (type != null)
            {
                PropertyInfo property = type.GetProperty(name, InstanceFlags);
                if (property != null)
                {
                    return property;
                }

                type = type.BaseType;
            }

            return null;
        }

        private static MethodInfo GetMethodRecursive(Type type, string name, params Type[] parameterTypes)
        {
            while (type != null)
            {
                MethodInfo method = type.GetMethod(name, InstanceFlags, null, parameterTypes, null);
                if (method != null)
                {
                    return method;
                }

                type = type.BaseType;
            }

            return null;
        }

        private static string BuildUniqueScreenshotPath(string requestedFileName)
        {
            string fileName = string.IsNullOrWhiteSpace(requestedFileName)
                ? "game-view-" + DateTime.Now.ToString("yyyyMMdd-HHmmss")
                : requestedFileName.Trim();
            fileName = SanitizeFileName(fileName);

            if (!fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                fileName += ".png";
            }

            string folder = Path.Combine(Application.dataPath, "Screenshots");
            Directory.CreateDirectory(folder);

            string fullPath = Path.Combine(folder, fileName);
            if (!File.Exists(fullPath))
            {
                return Normalize(fullPath);
            }

            string baseName = Path.GetFileNameWithoutExtension(fileName);
            string extension = Path.GetExtension(fileName);
            int counter = 1;
            string candidate;
            do
            {
                candidate = Path.Combine(folder, baseName + "-" + counter + extension);
                counter++;
            }
            while (File.Exists(candidate));

            return Normalize(candidate);
        }

        private static string ToAssetsRelativePath(string fullPath)
        {
            string normalized = Normalize(fullPath);
            string assetsRoot = Normalize(Application.dataPath);
            if (normalized.StartsWith(assetsRoot, StringComparison.OrdinalIgnoreCase))
            {
                return "Assets" + normalized.Substring(assetsRoot.Length);
            }

            return normalized;
        }

        private static string SanitizeFileName(string fileName)
        {
            char[] invalidChars = Path.GetInvalidFileNameChars();
            char[] cleaned = fileName
                .Select(ch => invalidChars.Contains(ch) ? '_' : ch)
                .ToArray();
            string sanitized = new string(cleaned);
            return string.IsNullOrWhiteSpace(sanitized) ? "game-view" : sanitized;
        }

        private static string Normalize(string path)
        {
            return path.Replace('\\', '/');
        }
    }
}
