using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Yu5h1Lib.Tests
{
    /// <summary>
    ///   A temporary orthographic camera that renders into a RenderTexture under URP, with helpers to
    ///   isolate scene lights, add controlled lights and sample the result at world positions, for
    ///   the pixel checks of ParticleRendering 1.2.0.
    /// </summary>
    internal sealed class ParticleRenderRig : IDisposable
    {
        public static readonly Color Background = new Color(0f, 0f, 1f, 1f);

        readonly GameObject _object;
        readonly RenderTexture _target;
        readonly Texture2D _readback;
        readonly int _size;
        readonly List<GameObject> _lightObjects = new List<GameObject>();
        readonly List<Light> _isolatedLights = new List<Light>();
        readonly RenderPipelineAsset _previousQualityPipeline;
        readonly RenderPipelineAsset _previousDefaultPipeline;
        readonly UniversalRendererData _rendererData;
        readonly UniversalRenderPipelineAsset _pipelineAsset;
        readonly bool _restoresPipeline;
        AmbientMode _previousAmbientMode;
        Color _previousAmbientLight;
        float _previousAmbientIntensity;
        DefaultReflectionMode _previousReflectionMode;
        float _previousReflectionIntensity;
        bool _previousFog;
        bool _restoresAmbient;

        public ParticleRenderRig(
            Vector3 position,
            Quaternion rotation,
            float orthographicSize,
            int size = 256,
            bool useRenderingLayers = false)
        {
            if (!(GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset active)
                || (useRenderingLayers && !active.useRenderingLayers))
            {
                _previousQualityPipeline = QualitySettings.renderPipeline;
                _previousDefaultPipeline = GraphicsSettings.defaultRenderPipeline;
                _restoresPipeline = true;
                _rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
                _rendererData.hideFlags = HideFlags.HideAndDontSave;
                ResourceReloader.ReloadAllNullIn(_rendererData, UniversalRenderPipelineAsset.packagePath);
                _pipelineAsset = UniversalRenderPipelineAsset.Create(_rendererData);
                _pipelineAsset.hideFlags = HideFlags.HideAndDontSave;
                _pipelineAsset.supportsHDR = false;
                _pipelineAsset.msaaSampleCount = 1;
                if (useRenderingLayers)
                {
                    var serialized = new SerializedObject(_pipelineAsset);
                    SerializedProperty lightLayers = serialized.FindProperty("m_SupportsLightLayers");
                    if (lightLayers != null)
                        lightLayers.boolValue = true;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                }
                QualitySettings.renderPipeline = _pipelineAsset;
                GraphicsSettings.defaultRenderPipeline = _pipelineAsset;
            }

            _size = size;
            _object = new GameObject("RenderRig") { hideFlags = HideFlags.HideAndDontSave };
            Camera = _object.AddComponent<Camera>();
            Camera.enabled = false;
            Camera.orthographic = true;
            Camera.orthographicSize = orthographicSize;
            Camera.nearClipPlane = 0.1f;
            Camera.farClipPlane = 100f;
            Camera.clearFlags = CameraClearFlags.SolidColor;
            Camera.backgroundColor = Background;
            Camera.allowMSAA = false;
            Camera.allowHDR = false;
            _object.transform.SetPositionAndRotation(position, rotation);
            _target = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32);
            Camera.targetTexture = _target;
            _readback = new Texture2D(size, size, TextureFormat.RGBA32, false);
        }

        public Camera Camera { get; }

        public void IsolateLights()
        {
            foreach (Light light in ObjectUtility.FindObjects<Light>(false))
            {
                if (light == null || !light.enabled || _lightObjects.Contains(light.gameObject))
                    continue;
                light.enabled = false;
                _isolatedLights.Add(light);
            }
        }

        public void SetFlatAmbient(Color ambient, float reflectionIntensity = 0f)
        {
            if (!_restoresAmbient)
            {
                _previousAmbientMode = RenderSettings.ambientMode;
                _previousAmbientLight = RenderSettings.ambientLight;
                _previousAmbientIntensity = RenderSettings.ambientIntensity;
                _previousReflectionMode = RenderSettings.defaultReflectionMode;
                _previousReflectionIntensity = RenderSettings.reflectionIntensity;
                _previousFog = RenderSettings.fog;
                _restoresAmbient = true;
            }
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = ambient;
            RenderSettings.ambientIntensity = 1f;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
            RenderSettings.reflectionIntensity = reflectionIntensity;
            RenderSettings.fog = false;
        }

        public Light AddLight(
            LightType type,
            Vector3 position,
            Quaternion rotation,
            Color color,
            float intensity = 1f,
            float range = 10f,
            uint renderingLayers = 1u)
        {
            var go = new GameObject($"Rig{type}Light") { hideFlags = HideFlags.HideAndDontSave };
            _lightObjects.Add(go);
            go.transform.SetPositionAndRotation(position, rotation);
            var light = go.AddComponent<Light>();
            light.type = type;
            light.color = color;
            light.intensity = intensity;
            light.range = range;
            light.shadows = LightShadows.None;
            light.GetUniversalAdditionalLightData().renderingLayers = renderingLayers;
            return light;
        }

        public void Render()
        {
            Camera.Render();
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = _target;
            _readback.ReadPixels(new Rect(0, 0, _size, _size), 0, 0);
            RenderTexture.active = previous;
        }

        public Vector2Int Pixel(Vector3 world)
        {
            Vector3 viewport = Camera.WorldToViewportPoint(world);
            return new Vector2Int(Mathf.FloorToInt(viewport.x * _size), Mathf.FloorToInt(viewport.y * _size));
        }

        public Color Sample(Vector3 world)
        {
            Vector2Int pixel = Pixel(world);
            return _readback.GetPixel(Mathf.Clamp(pixel.x, 0, _size - 1), Mathf.Clamp(pixel.y, 0, _size - 1));
        }

        public Color Sample(int x, int y) => _readback.GetPixel(x, y);

        public static bool IsBackground(Color color) =>
            color.b > 0.9f && color.r < 0.1f && color.g < 0.1f;

        public bool IsDrawn(Vector3 world) => !IsBackground(Sample(world));

        public int CountDrawnInRow(int y)
        {
            int count = 0;
            for (int x = 0; x < _size; x++)
                if (!IsBackground(_readback.GetPixel(x, y)))
                    count++;
            return count;
        }

        public int CountDrawnInColumn(int x)
        {
            int count = 0;
            for (int y = 0; y < _size; y++)
                if (!IsBackground(_readback.GetPixel(x, y)))
                    count++;
            return count;
        }

        public int CountDrawn()
        {
            int count = 0;
            Color[] pixels = _readback.GetPixels();
            foreach (Color pixel in pixels)
                if (!IsBackground(pixel))
                    count++;
            return count;
        }

        public void Dispose()
        {
            Camera.targetTexture = null;
            foreach (GameObject lightObject in _lightObjects)
                if (lightObject != null)
                    UnityEngine.Object.DestroyImmediate(lightObject);
            _lightObjects.Clear();
            foreach (Light light in _isolatedLights)
                if (light != null)
                    light.enabled = true;
            _isolatedLights.Clear();
            if (_restoresAmbient)
            {
                RenderSettings.ambientMode = _previousAmbientMode;
                RenderSettings.ambientLight = _previousAmbientLight;
                RenderSettings.ambientIntensity = _previousAmbientIntensity;
                RenderSettings.defaultReflectionMode = _previousReflectionMode;
                RenderSettings.reflectionIntensity = _previousReflectionIntensity;
                RenderSettings.fog = _previousFog;
            }
            if (_restoresPipeline)
            {
                QualitySettings.renderPipeline = _previousQualityPipeline;
                GraphicsSettings.defaultRenderPipeline = _previousDefaultPipeline;
                if (_pipelineAsset != null)
                    UnityEngine.Object.DestroyImmediate(_pipelineAsset);
                if (_rendererData != null)
                    UnityEngine.Object.DestroyImmediate(_rendererData);
            }
            UnityEngine.Object.DestroyImmediate(_object);
            UnityEngine.Object.DestroyImmediate(_target);
            UnityEngine.Object.DestroyImmediate(_readback);
        }
    }
}
