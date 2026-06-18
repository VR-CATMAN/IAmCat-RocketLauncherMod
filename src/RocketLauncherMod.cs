// RocketLauncherMod.cs
// Unofficial MelonLoader mod for I Am Cat.
// Adds a rocket launcher, explosive projectiles, ragdoll blast behavior, and player rocket jumping.
//
// Public release note:
// - Third-party Asset Store assets are not included.
// - If no custom AssetBundle is found, the mod uses built-in primitive fallback models.
// - Game files, extracted assets, and decompiled game code are not included.

using System;
using System.Collections.Generic;
using System.IO;
using MelonLoader;
using MelonLoader.Utils;
using UnityEngine;
using UnityEngine.XR;

[assembly: MelonInfo(typeof(IamCatRocketLauncherMod.RocketLauncherMod), "I Am Cat Rocket Launcher Mod", "1.0.0", "VR-CATMAN")]
[assembly: MelonColor(255, 255, 120, 40)]

namespace IamCatRocketLauncherMod
{
    public class RocketLauncherMod : MelonMod
    {
        // Optional custom AssetBundle path.
        // The public release does not include third-party model/audio assets.
        // If this bundle is missing, the mod uses built-in primitive fallback models.
        private const string BundleRelativePath = "UserData/RocketLauncherMod/rocketlauncher_assets.bundle";

        // Recommended custom AssetBundle prefab paths.
        // The loader also searches discovered asset names, so exact paths are not mandatory.
        private const string LauncherPrefabPath = "assets/rocketlauncher/prefabs/rocketlauncher.prefab";
        private const string MissilePrefabPath = "assets/rocketlauncher/prefabs/missile.prefab";

        private const string LauncherPrefabShortName = "RocketLauncher";
        private const string MissilePrefabShortName = "Missile";
        private const string MuzzleName = "Muzzle";

        private UnityEngine.AssetBundle _assetBundle;
        private string[] _assetNames = Array.Empty<string>();
        private bool _assetBundleLoadAttempted;

        private GameObject _launcherRoot;
        private GameObject _launcherVisualInstance;
        private Transform _muzzleTransform;

        private readonly List<ProjectileState> _projectiles = new List<ProjectileState>();
        private readonly List<TimedMarker> _hitMarkers = new List<TimedMarker>();
        private readonly List<VfxObject> _vfxObjects = new List<VfxObject>();

        private readonly System.Random _random = new System.Random(114514);
        private AudioClip _fireClip;
        private AudioClip _explosionClip;

        private bool _isEquipped;
        private bool _prevRightB;
        private bool _prevRightTrigger;
        private bool _loggedRightHandReady;

        private float _lastFireTime = -999f;

        // ===== Launcher pose =====
        private readonly Vector3 _launcherLocalPosition = new Vector3(0.03f, -0.03f, 0.12f);
        private readonly Quaternion _launcherLocalRotation = Quaternion.Euler(90f, 0f, 0f);

        // ロケラン本体サイズ。Phase6.5で見えた値。
        private readonly Vector3 _visualLocalPosition = Vector3.zero;
        private readonly Quaternion _visualLocalRotation = Quaternion.identity;
        private readonly Vector3 _visualLocalScale = Vector3.one * 0.20f;

        // ミサイル弾の見た目調整。
        // デカい/小さい場合はまずここを調整。
        private readonly Vector3 _missileLocalScale = Vector3.one * 0.20f;

        // ミサイルPrefabの元向きがMuzzle.forwardと合わない場合はここを調整。
        // まずはidentity。変な向きなら Euler(0,90,0) / Euler(90,0,0) / Euler(0,0,90) あたりを試す。
        private readonly Quaternion _missileLocalRotationOffset = Quaternion.identity;

        // 元Material/Shaderがゲーム側で見えないことがあったため、ランタイムでUnlit化する。
        private static readonly bool ForceVisibleLauncherMaterial = true;
        private static readonly bool ForceVisibleMissileMaterial = true;

        // 元MaterialにTextureがあれば、Unlit化しつつTextureだけ引き継ぐ。
        private static readonly bool TryPreserveOriginalTexture = true;

        private const float ProjectileSpeed = 12.0f;
        private const float ProjectileLifeTime = 4.0f;
        private const float FireCooldown = 0.25f;

        // Raycast衝突判定用。見た目モデルのColliderは使わない。
        private const float MuzzleForwardOffset = 0.08f;

        // ミサイルPrefabがロードできなかったときのfallback黄色Sphere用。
        private const float FallbackProjectileRadius = 0.06f;

        private const float HitMarkerLifeTime = 0.7f;
        private const float ExplosionMarkerLifeTime = 0.25f;

        private const float ExplosionRadius = 4.2f;

        // Phase9.1は動画映え優先の強め設定。
        private const float ExplosionForce = 850.0f;
        private const float ExplosionUpwardsModifier = 1.7f;

        // VelocityChangeは質量差をある程度無視して速度を直接変える。
        private const float ExplosionVelocityChange = 11.5f;
        private const float DirectHitVelocityChange = 22.0f;
        private const float ExplosionUpwardBias = 1.15f;
        private const float ExplosionTorqueVelocityChange = 22.0f;
        private const float ExplosionOffCenterImpulse = 9.0f;
        private const float ExplosionMinFalloff = 0.35f;
        private const float ExplosionMaxAngularVelocity = 80.0f;

        // Phase9.1: kinematicを解除して、NPC/特殊オブジェクトも吹っ飛ばす実験版。
        // 壊れ方が激しすぎる場合は false に戻す。
        private static readonly bool AllowKinematicRagdollBlast = true;

        // FreezePosition/FreezeRotationでスライドしか起きない物があるので解除する。
        // 壊れ方が激しすぎる場合は false に戻す。
        private static readonly bool ClearRigidbodyConstraintsOnBlast = true;

        // VFXやデバッグ弾にRaycastが当たらないようにIgnore Raycastレイヤーへ送る。
        private const int IgnoreRaycastLayer = 2;

        // Phase9.2: 自分が爆風でひっくり返らないように、Camera/HMD/手元周辺の自分系Rigidbodyは除外する。
        private static readonly bool ProtectLocalPlayerFromBlast = true;

        // 無条件に守る距離は小さめ。近くの物を全部守ると、手元の物まで吹っ飛ばなくなるため。
        private const float PlayerHmdHardProtectionRadius = 0.65f;
        private const float PlayerHandHardProtectionRadius = 0.42f;

        // 名前や階層が自分っぽい場合は少し広めに守る。
        private const float PlayerRigKeywordProtectionRadius = 2.20f;

        private int _selfProtectionLogCount;

        // ===== Phase10 Player Rocket Jump =====
        // 自分はラグドール化させず、ND-Player/Locomotionにだけ速度を足してTF2風ロケットジャンプをする。
        private static readonly bool EnablePlayerRocketJump = true;

        // 爆心地からこの距離以内ならロケットジャンプ発動。
        private const float PlayerRocketJumpRadius = 4.8f;

        // ロケットジャンプの強さ。強すぎたら 6.5f、弱ければ 10.5f くらい。
        private const float PlayerRocketJumpVelocityChange = 8.5f;

        // 直撃/至近距離の強さ。
        private const float PlayerRocketJumpCloseVelocityChange = 11.5f;

        // 上方向成分。TF2っぽく「下に撃つと上がる」感じを優先。
        private const float PlayerRocketJumpUpwardBias = 1.55f;

        // 最低でもこれくらいの上向き速度にする。低すぎると横に滑るだけになる。
        private const float PlayerRocketJumpMinUpVelocity = 5.5f;

        // 連続爆発で過剰に跳ねすぎるのを抑える。連続ロケジャンしたいなら 0.05f くらい。
        private const float PlayerRocketJumpCooldown = 0.12f;

        private float _lastPlayerRocketJumpTime = -999f;
        private int _playerRocketJumpLogCount;
        private Rigidbody _cachedPlayerRocketJumpRigidbody;

        // ===== Phase8.2 VFX / Sound =====
        private const float FireSoundVolume = 1.0f;
        private const float ExplosionSoundVolume = 1.0f;
        private const float AudioMinDistance = 1.0f;
        private const float AudioMaxDistance = 22.0f;

        private static readonly string[] FireAudioKeywords =
        {
            "rocket_fire",
            "fire",
            "launch",
            "shot",
            "shoot"
        };

        private static readonly string[] ExplosionAudioKeywords =
        {
            "rocket_explosion",
            "explosion",
            "explode",
            "boom"
        };

        public override void OnInitializeMelon()
        {
            MelonLogger.Msg("I Am Cat Rocket Launcher Mod loaded.");
            MelonLogger.Msg("Right B / Secondary Button: Equip or unequip launcher.");
            MelonLogger.Msg("Right Trigger: Fire rocket.");
            MelonLogger.Msg("If no AssetBundle is found, built-in primitive fallback models will be used.");

            TryLoadAssetBundle();
            EnsureAudioClips();
        }

        public override void OnDeinitializeMelon()
        {
            try
            {
                if (_assetBundle != null)
                {
                    _assetBundle.Unload(false);
                    _assetBundle = null;
                    MelonLogger.Msg("AssetBundle unloaded.");
                }
            }
            catch (Exception ex)
            {
                MelonLogger.Warning($"Failed to unload AssetBundle: {ex}");
            }
        }

        public override void OnUpdate()
        {
            UpdateInput();
            UpdateLauncherFollow();
            UpdateProjectiles();
            UpdateHitMarkers();
            UpdateVfxObjects();
        }

        private bool TryLoadAssetBundle()
        {
            if (_assetBundle != null)
                return true;

            if (_assetBundleLoadAttempted)
                return false;

            _assetBundleLoadAttempted = true;

            string bundlePath = Path.Combine(MelonEnvironment.GameRootDirectory, BundleRelativePath);

            MelonLogger.Msg($"Checking optional AssetBundle: {bundlePath}");

            if (!File.Exists(bundlePath))
            {
                MelonLogger.Warning("Optional AssetBundle not found. Built-in primitive fallback models will be used.");
                MelonLogger.Warning("To use custom models, place your own bundle at: I Am Cat/UserData/RocketLauncherMod/rocketlauncher_assets.bundle");
                return false;
            }

            _assetBundle = UnityEngine.AssetBundle.LoadFromFile(bundlePath);

            if (_assetBundle == null)
            {
                MelonLogger.Warning("AssetBundle.LoadFromFile returned null. Built-in primitive fallback models will be used.");
                return false;
            }

            try
            {
                _assetNames = _assetBundle.GetAllAssetNames();

                MelonLogger.Msg("AssetBundle asset names:");
                for (int i = 0; i < _assetNames.Length; i++)
                {
                    MelonLogger.Msg($"  [{i}] {_assetNames[i]}");
                }
            }
            catch (Exception ex)
            {
                _assetNames = Array.Empty<string>();
                MelonLogger.Warning($"Failed to list asset names: {ex}");
            }

            return true;
        }

        private GameObject LoadLauncherPrefabNow()
        {
            GameObject prefab = LoadPrefabFromBundle(
                LauncherPrefabPath,
                LauncherPrefabShortName,
                "rocketlauncher.prefab",
                "RocketLauncher"
            );

            if (prefab == null)
            {
                MelonLogger.Warning("RocketLauncher prefab could not be loaded from AssetBundle. Built-in primitive fallback launcher will be used.");
                return null;
            }

            Transform prefabMuzzle = FindChildRecursive(prefab.transform, MuzzleName);

            if (prefabMuzzle == null)
                MelonLogger.Warning($"Launcher prefab loaded, but child '{MuzzleName}' was not found.");
            else
                MelonLogger.Msg($"Launcher prefab loaded. Muzzle found on prefab: {GetTransformPath(prefabMuzzle)}");

            return prefab;
        }

        private GameObject LoadMissilePrefabNow()
        {
            GameObject prefab = LoadPrefabFromBundle(
                MissilePrefabPath,
                MissilePrefabShortName,
                "missile closed pefab.prefab",
                "Missile"
            );

            if (prefab == null)
            {
                MelonLogger.Warning("Missile Closed Prefab could not be loaded. Falling back to yellow Sphere projectile.");
            }
            else
            {
                MelonLogger.Msg($"Missile prefab loaded: {prefab.name}");
            }

            return prefab;
        }

        private GameObject LoadPrefabFromBundle(string fixedPath, string shortName, string endsWithName, string labelForLog)
        {
            if (!TryLoadAssetBundle())
                return null;

            GameObject prefab = null;

            try
            {
                prefab = _assetBundle.LoadAsset<GameObject>(fixedPath);
            }
            catch (Exception ex)
            {
                MelonLogger.Warning($"{labelForLog}: LoadAsset by fixed path threw exception: {ex}");
            }

            if (prefab == null && _assetNames != null)
            {
                for (int i = 0; i < _assetNames.Length; i++)
                {
                    string name = _assetNames[i];

                    if (string.IsNullOrEmpty(name))
                        continue;

                    bool exactSuffixMatch = name.EndsWith(endsWithName, StringComparison.OrdinalIgnoreCase);
                    bool missileTypoFallbackMatch =
                        labelForLog == "Missile"
                        && name.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)
                        && name.IndexOf("missile", StringComparison.OrdinalIgnoreCase) >= 0
                        && (
                            name.IndexOf("closed", StringComparison.OrdinalIgnoreCase) >= 0
                            || name.IndexOf("close", StringComparison.OrdinalIgnoreCase) >= 0
                        );

                    if (!exactSuffixMatch && !missileTypoFallbackMatch)
                        continue;

                    MelonLogger.Msg($"{labelForLog}: trying LoadAsset by discovered name: {name}");

                    try
                    {
                        prefab = _assetBundle.LoadAsset<GameObject>(name);
                    }
                    catch (Exception ex)
                    {
                        MelonLogger.Warning($"{labelForLog}: LoadAsset by discovered name threw exception: {ex}");
                    }

                    if (prefab != null)
                        break;
                }
            }

            if (prefab == null)
            {
                MelonLogger.Warning($"{labelForLog}: LoadAsset by path/discovered name failed. Trying short name: {shortName}");

                try
                {
                    prefab = _assetBundle.LoadAsset<GameObject>(shortName);
                }
                catch (Exception ex)
                {
                    MelonLogger.Warning($"{labelForLog}: LoadAsset by short name threw exception: {ex}");
                }
            }

            return prefab;
        }

        private void UpdateInput()
        {
            InputDevice rightHand = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);

            if (!rightHand.isValid)
            {
                _prevRightB = false;
                _prevRightTrigger = false;
                return;
            }

            if (!_loggedRightHandReady)
            {
                _loggedRightHandReady = true;
                MelonLogger.Msg($"Right hand XR device found: {rightHand.name}");
            }

            rightHand.TryGetFeatureValue(CommonUsages.secondaryButton, out bool currentRightB);
            rightHand.TryGetFeatureValue(CommonUsages.triggerButton, out bool currentRightTrigger);

            bool bPressedThisFrame = currentRightB && !_prevRightB;
            bool triggerPressedThisFrame = currentRightTrigger && !_prevRightTrigger;

            _prevRightB = currentRightB;
            _prevRightTrigger = currentRightTrigger;

            if (bPressedThisFrame)
            {
                ToggleLauncher();
            }

            if (triggerPressedThisFrame)
            {
                TryFireProjectile();
            }
        }

        private void ToggleLauncher()
        {
            MelonLogger.Msg($"B pressed. equipped={_isEquipped}, rootNull={(_launcherRoot == null)}");

            if (_isEquipped)
            {
                _isEquipped = false;

                if (_launcherRoot != null)
                    _launcherRoot.SetActive(false);

                MelonLogger.Msg("Launcher unequipped.");
                return;
            }

            if (_launcherRoot == null)
            {
                bool created = CreateLauncherVisualOnDemand();

                if (!created)
                {
                    MelonLogger.Error("Cannot equip launcher because CreateLauncherVisualOnDemand failed.");
                    return;
                }
            }

            _isEquipped = true;
            _launcherRoot.SetActive(true);
            UpdateLauncherFollow();

            MelonLogger.Msg("Launcher equipped.");
        }

        private bool CreateLauncherVisualOnDemand()
        {
            GameObject prefab = LoadLauncherPrefabNow();

            if (prefab == null)
                return CreatePrimitiveFallbackLauncherOnDemand();

            try
            {
                _launcherRoot = new GameObject("RocketLauncher_Root");
                UnityEngine.Object.DontDestroyOnLoad(_launcherRoot);

                _launcherVisualInstance = UnityEngine.Object.Instantiate(prefab);
                _launcherVisualInstance.name = "RocketLauncher_Visual";
                _launcherVisualInstance.transform.SetParent(_launcherRoot.transform, false);
                _launcherVisualInstance.transform.localPosition = _visualLocalPosition;
                _launcherVisualInstance.transform.localRotation = _visualLocalRotation;
                _launcherVisualInstance.transform.localScale = _visualLocalScale;

                RemovePhysicsComponentsRecursive(_launcherVisualInstance);

                _muzzleTransform = FindChildRecursive(_launcherVisualInstance.transform, MuzzleName);

                if (_muzzleTransform == null)
                {
                    MelonLogger.Warning($"Muzzle '{MuzzleName}' not found on instantiated launcher. Creating fallback Muzzle.");
                    GameObject fallback = new GameObject("Muzzle_Fallback");
                    fallback.transform.SetParent(_launcherVisualInstance.transform, false);
                    fallback.transform.localPosition = new Vector3(0f, 0f, 0.42f);
                    fallback.transform.localRotation = Quaternion.identity;
                    _muzzleTransform = fallback.transform;
                }

                int rendererCount = 0;

                if (ForceVisibleLauncherMaterial)
                    rendererCount = ForceVisibleMaterialsRecursive(_launcherVisualInstance, new Color(0.85f, 0.95f, 0.85f, 1f), 1.5f);
                else
                    rendererCount = CountAndEnableRenderers(_launcherVisualInstance);

                _launcherRoot.SetActive(false);

                MelonLogger.Msg($"Launcher visual created from AssetBundle. rendererCount={rendererCount}, visualScale={FormatVec(_visualLocalScale)}, Muzzle={GetTransformPath(_muzzleTransform)}");
                return true;
            }
            catch (Exception ex)
            {
                MelonLogger.Error($"Failed to instantiate RocketLauncher prefab on demand: {ex}");
                return false;
            }
        }

        private bool CreatePrimitiveFallbackLauncherOnDemand()
        {
            try
            {
                _launcherRoot = new GameObject("RocketLauncher_Fallback_Root");
                UnityEngine.Object.DontDestroyOnLoad(_launcherRoot);

                _launcherVisualInstance = new GameObject("RocketLauncher_Fallback_Visual");
                _launcherVisualInstance.transform.SetParent(_launcherRoot.transform, false);
                _launcherVisualInstance.transform.localPosition = Vector3.zero;
                _launcherVisualInstance.transform.localRotation = Quaternion.identity;
                _launcherVisualInstance.transform.localScale = Vector3.one;

                // Simple placeholder model:
                // - Cylinder barrel
                // - Rear tube / grip / sight made from primitive objects
                // This avoids redistributing third-party Asset Store assets in the public release.
                CreateFallbackPrimitive(
                    PrimitiveType.Cylinder,
                    "Fallback_Barrel",
                    _launcherVisualInstance.transform,
                    new Vector3(0f, 0f, 0.16f),
                    Quaternion.Euler(90f, 0f, 0f),
                    new Vector3(0.055f, 0.34f, 0.055f),
                    new Color(0.18f, 0.20f, 0.18f, 1f),
                    0.6f
                );

                CreateFallbackPrimitive(
                    PrimitiveType.Cylinder,
                    "Fallback_RearTube",
                    _launcherVisualInstance.transform,
                    new Vector3(0f, 0f, -0.12f),
                    Quaternion.Euler(90f, 0f, 0f),
                    new Vector3(0.075f, 0.18f, 0.075f),
                    new Color(0.10f, 0.12f, 0.10f, 1f),
                    0.6f
                );

                CreateFallbackPrimitive(
                    PrimitiveType.Cube,
                    "Fallback_Grip",
                    _launcherVisualInstance.transform,
                    new Vector3(0f, -0.14f, 0.02f),
                    Quaternion.Euler(12f, 0f, 0f),
                    new Vector3(0.07f, 0.18f, 0.045f),
                    new Color(0.12f, 0.08f, 0.045f, 1f),
                    0.6f
                );

                CreateFallbackPrimitive(
                    PrimitiveType.Cube,
                    "Fallback_Sight",
                    _launcherVisualInstance.transform,
                    new Vector3(0f, 0.075f, 0.08f),
                    Quaternion.identity,
                    new Vector3(0.05f, 0.035f, 0.18f),
                    new Color(0.07f, 0.08f, 0.07f, 1f),
                    0.6f
                );

                CreateFallbackPrimitive(
                    PrimitiveType.Sphere,
                    "Fallback_MuzzleTip",
                    _launcherVisualInstance.transform,
                    new Vector3(0f, 0f, 0.52f),
                    Quaternion.identity,
                    new Vector3(0.13f, 0.13f, 0.13f),
                    new Color(0.24f, 0.24f, 0.20f, 1f),
                    0.7f
                );

                GameObject muzzle = new GameObject(MuzzleName);
                muzzle.transform.SetParent(_launcherVisualInstance.transform, false);
                muzzle.transform.localPosition = new Vector3(0f, 0f, 0.58f);
                muzzle.transform.localRotation = Quaternion.identity;
                _muzzleTransform = muzzle.transform;

                SetLayerRecursive(_launcherRoot, IgnoreRaycastLayer);
                _launcherRoot.SetActive(false);

                MelonLogger.Msg($"Primitive fallback launcher created. Muzzle={GetTransformPath(_muzzleTransform)}");
                return true;
            }
            catch (Exception ex)
            {
                MelonLogger.Error($"Failed to create primitive fallback launcher: {ex}");
                return false;
            }
        }

        private GameObject CreateFallbackPrimitive(
            PrimitiveType primitiveType,
            string name,
            Transform parent,
            Vector3 localPosition,
            Quaternion localRotation,
            Vector3 localScale,
            Color color,
            float emissionMultiplier
        )
        {
            GameObject go = GameObject.CreatePrimitive(primitiveType);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            go.transform.localRotation = localRotation;
            go.transform.localScale = localScale;

            RemoveCollider(go);
            ApplyVisibleMaterial(go, color, emissionMultiplier);
            SetLayerRecursive(go, IgnoreRaycastLayer);

            return go;
        }

        private void UpdateLauncherFollow()
        {
            if (!_isEquipped || _launcherRoot == null)
                return;

            if (!TryGetRightHandWorldPose(out Vector3 handWorldPos, out Quaternion handWorldRot))
                return;

            _launcherRoot.transform.position = handWorldPos + handWorldRot * _launcherLocalPosition;
            _launcherRoot.transform.rotation = handWorldRot * _launcherLocalRotation;
        }

        private void TryFireProjectile()
        {
            if (!_isEquipped || _launcherRoot == null || _muzzleTransform == null)
            {
                MelonLogger.Msg("Right Trigger pressed, but launcher is not equipped or Muzzle is missing.");
                return;
            }

            if (Time.time - _lastFireTime < FireCooldown)
                return;

            _lastFireTime = Time.time;

            Vector3 direction = _muzzleTransform.forward.normalized;

            if (direction.sqrMagnitude < 0.001f)
            {
                direction = _launcherRoot.transform.forward.normalized;
            }

            Vector3 startPos = _muzzleTransform.position + direction * MuzzleForwardOffset;

            SpawnMuzzleFlash(startPos, direction);
            PlayFireSound(startPos);

            GameObject projectile = CreateMissileProjectileVisual(startPos, direction);

            _projectiles.Add(new ProjectileState(projectile, direction, Time.time, startPos));

            MelonLogger.Msg($"Fired missile projectile. start={FormatVec(startPos)}, dir={FormatVec(direction)}");
        }

        private GameObject CreateMissileProjectileVisual(Vector3 startPos, Vector3 direction)
        {
            GameObject missilePrefab = LoadMissilePrefabNow();

            if (missilePrefab == null)
                return CreateFallbackSphereProjectile(startPos, direction);

            GameObject projectile = null;

            try
            {
                projectile = UnityEngine.Object.Instantiate(missilePrefab);
                projectile.name = "RocketLauncher_MissileProjectile";
                SetLayerRecursive(projectile, IgnoreRaycastLayer);
                projectile.transform.position = startPos;
                projectile.transform.rotation = Quaternion.LookRotation(direction, Vector3.up) * _missileLocalRotationOffset;
                projectile.transform.localScale = _missileLocalScale;

                RemovePhysicsComponentsRecursive(projectile);

                if (ForceVisibleMissileMaterial)
                    ForceVisibleMaterialsRecursive(projectile, new Color(1f, 0.85f, 0.35f, 1f), 1.5f);
                else
                    CountAndEnableRenderers(projectile);

                UnityEngine.Object.DontDestroyOnLoad(projectile);
                return projectile;
            }
            catch (Exception ex)
            {
                MelonLogger.Error($"Failed to instantiate missile projectile prefab. Falling back to yellow Sphere. ex={ex}");

                if (projectile != null)
                    UnityEngine.Object.Destroy(projectile);

                return CreateFallbackSphereProjectile(startPos, direction);
            }
        }

        private GameObject CreateFallbackSphereProjectile(Vector3 startPos, Vector3 direction)
        {
            GameObject projectile = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            projectile.name = "RocketLauncher_FallbackSphereProjectile";
            SetLayerRecursive(projectile, IgnoreRaycastLayer);
            projectile.transform.position = startPos;
            projectile.transform.rotation = Quaternion.LookRotation(direction, Vector3.up);
            projectile.transform.localScale = Vector3.one * (FallbackProjectileRadius * 2f);
            RemoveCollider(projectile);
            ApplyVisibleMaterial(projectile, new Color(1f, 0.85f, 0f, 1f), 3f);
            UnityEngine.Object.DontDestroyOnLoad(projectile);
            return projectile;
        }

        private void UpdateProjectiles()
        {
            if (_projectiles.Count == 0)
                return;

            float dt = Time.deltaTime;
            float now = Time.time;

            for (int i = _projectiles.Count - 1; i >= 0; i--)
            {
                ProjectileState p = _projectiles[i];

                if (p.GameObject == null)
                {
                    _projectiles.RemoveAt(i);
                    continue;
                }

                if (now - p.SpawnTime > ProjectileLifeTime)
                {
                    UnityEngine.Object.Destroy(p.GameObject);
                    _projectiles.RemoveAt(i);
                    MelonLogger.Msg("Projectile lifetime ended. Destroyed.");
                    continue;
                }

                Vector3 prevPos = p.PreviousPosition;
                Vector3 nextPos = prevPos + p.Direction * ProjectileSpeed * dt;
                Vector3 move = nextPos - prevPos;
                float distance = move.magnitude;

                if (distance > 0.0001f)
                {
                    Vector3 rayDir = move / distance;

                    int raycastMask = ~(1 << IgnoreRaycastLayer);

                    if (Physics.Raycast(prevPos, rayDir, out RaycastHit hit, distance, raycastMask, QueryTriggerInteraction.Ignore))
                    {
                        p.GameObject.transform.position = hit.point;

                        SpawnHitMarker(hit.point, hit.normal);
                        ExplodeAt(hit.point, hit.collider, hit.normal);

                        UnityEngine.Object.Destroy(p.GameObject);
                        _projectiles.RemoveAt(i);

                        string hitName = hit.collider != null ? hit.collider.gameObject.name : "null";
                        MelonLogger.Msg(
                            $"Missile projectile hit and exploded. object={hitName}, " +
                            $"point={FormatVec(hit.point)}, normal={FormatVec(hit.normal)}, " +
                            $"radius={ExplosionRadius:0.00}, force={ExplosionForce:0.00}. Destroyed."
                        );
                        continue;
                    }
                }

                p.GameObject.transform.position = nextPos;
                p.PreviousPosition = nextPos;
            }
        }

        private void ExplodeAt(Vector3 center, Collider directHitCollider, Vector3 hitNormal)
        {
            Collider[] hits = Physics.OverlapSphere(center, ExplosionRadius, ~0, QueryTriggerInteraction.Ignore);

            List<Rigidbody> affectedRigidbodies = new List<Rigidbody>();
            int colliderWithRigidbodyCount = 0;
            int selfProtectedCount = 0;
            int kinematicSkippedCount = 0;
            int kinematicEnabledCount = 0;

            for (int i = 0; i < hits.Length; i++)
            {
                Collider c = hits[i];

                if (c == null)
                    continue;

                Rigidbody rb = c.attachedRigidbody;

                if (rb == null)
                    continue;

                colliderWithRigidbodyCount++;

                if (ContainsRigidbody(affectedRigidbodies, rb))
                    continue;

                if (ProtectLocalPlayerFromBlast && IsLocalPlayerRigidbody(rb))
                {
                    selfProtectedCount++;

                    if (_selfProtectionLogCount < 12)
                    {
                        _selfProtectionLogCount++;
                        MelonLogger.Msg($"Self protected from blast: rb={GetTransformPath(rb.transform)}, center={FormatVec(rb.worldCenterOfMass)}");
                    }

                    continue;
                }

                if (rb.isKinematic)
                {
                    if (AllowKinematicRagdollBlast)
                    {
                        try
                        {
                            rb.isKinematic = false;
                            rb.useGravity = true;
                            rb.detectCollisions = true;
                            kinematicEnabledCount++;
                        }
                        catch
                        {
                            kinematicSkippedCount++;
                            continue;
                        }
                    }
                    else
                    {
                        kinematicSkippedCount++;
                        continue;
                    }
                }

                try
                {
                    if (ClearRigidbodyConstraintsOnBlast)
                        rb.constraints = RigidbodyConstraints.None;
                }
                catch
                {
                    // Some IL2CPP/engine objects may reject constraint changes. Ignore and continue.
                }

                affectedRigidbodies.Add(rb);
            }

            Rigidbody directHitRb = directHitCollider != null ? directHitCollider.attachedRigidbody : null;

            int appliedCount = 0;
            int directBoostCount = 0;

            for (int i = 0; i < affectedRigidbodies.Count; i++)
            {
                Rigidbody rb = affectedRigidbodies[i];

                if (rb == null)
                    continue;

                if (rb.isKinematic)
                    continue;

                Vector3 rbCenter = rb.worldCenterOfMass;
                Vector3 rawDir = rbCenter - center;

                if (rawDir.sqrMagnitude < 0.0001f)
                {
                    rawDir = hitNormal.sqrMagnitude > 0.0001f ? hitNormal.normalized : Vector3.up;
                }

                float distance = rawDir.magnitude;
                float normalizedDistance = Mathf.Clamp01(distance / ExplosionRadius);
                float falloff = Mathf.Lerp(1.0f, ExplosionMinFalloff, normalizedDistance);

                Vector3 horizontalDir = rawDir.normalized;

                // 横方向だけだとスライドになるので、上方向を混ぜて「吹き上げる」。
                Vector3 forceDir = (horizontalDir + Vector3.up * ExplosionUpwardBias).normalized;

                bool isDirectHit = directHitRb != null && rb == directHitRb;
                bool isVeryClose = distance < 0.75f;
                float velocityChange = (isDirectHit || isVeryClose)
                    ? DirectHitVelocityChange
                    : ExplosionVelocityChange * falloff;

                try
                {
                    rb.WakeUp();

                    if (rb.maxAngularVelocity < ExplosionMaxAngularVelocity)
                        rb.maxAngularVelocity = ExplosionMaxAngularVelocity;

                    // 旧Unity標準爆発も弱めに残す。
                    rb.AddExplosionForce(
                        ExplosionForce,
                        center,
                        ExplosionRadius,
                        ExplosionUpwardsModifier,
                        ForceMode.Impulse
                    );

                    // 質量に負けにくい本命の吹っ飛び。
                    rb.AddForce(forceDir * velocityChange, ForceMode.VelocityChange);

                    // 重心からずらした位置に力を加えて、横スライドではなく回転を作る。
                    Vector3 randomOffset = RandomUnitVector() * 0.22f;
                    Vector3 forcePoint = rbCenter - horizontalDir * 0.45f + randomOffset;
                    rb.AddForceAtPosition(forceDir * (ExplosionOffCenterImpulse * falloff), forcePoint, ForceMode.Impulse);

                    // さらに明示的にトルクを足す。これがラグドールっぽさのメイン。
                    Vector3 torqueAxis = Vector3.Cross(forceDir, Vector3.up);

                    if (torqueAxis.sqrMagnitude < 0.0001f)
                        torqueAxis = RandomUnitVector();

                    torqueAxis = (torqueAxis.normalized + RandomUnitVector() * 0.65f).normalized;

                    float torqueBoost = (isDirectHit || isVeryClose) ? 2.25f : 1.0f;
                    rb.AddTorque(
                        torqueAxis * (ExplosionTorqueVelocityChange * falloff * torqueBoost),
                        ForceMode.VelocityChange
                    );

                    if (isDirectHit || isVeryClose)
                        directBoostCount++;

                    appliedCount++;
                }
                catch (Exception ex)
                {
                    MelonLogger.Warning($"Failed to apply improved explosion force to rb={rb.name}: {ex.Message}");
                }
            }

            int playerRocketJumpApplied = TryApplyPlayerRocketJump(center);

            SpawnExplosionVfx(center);
            PlayExplosionSound(center);

            MelonLogger.Msg(
                $"Aggressive ragdoll explosion applied. center={FormatVec(center)}, " +
                $"colliders={hits.Length}, colliderRBs={colliderWithRigidbodyCount}, uniqueRBs={affectedRigidbodies.Count}, " +
                $"applied={appliedCount}, directBoost={directBoostCount}, selfProtected={selfProtectedCount}, playerRocketJump={playerRocketJumpApplied}, " +
                $"kinematicSkipped={kinematicSkippedCount}, kinematicEnabled={kinematicEnabledCount}, " +
                $"radius={ExplosionRadius:0.00}, vel={ExplosionVelocityChange:0.00}, directVel={DirectHitVelocityChange:0.00}, torque={ExplosionTorqueVelocityChange:0.00}"
            );
        }

        private int TryApplyPlayerRocketJump(Vector3 explosionCenter)
        {
            if (!EnablePlayerRocketJump)
                return 0;

            float now = Time.time;

            if (now - _lastPlayerRocketJumpTime < PlayerRocketJumpCooldown)
                return 0;

            Camera cam = Camera.main;

            if (cam == null)
                return 0;

            Vector3 playerPos = cam.transform.position;
            float distance = Vector3.Distance(playerPos, explosionCenter);

            if (distance > PlayerRocketJumpRadius)
                return 0;

            if (!TryGetPlayerRocketJumpRigidbody(out Rigidbody playerRb))
            {
                if (_playerRocketJumpLogCount < 8)
                {
                    _playerRocketJumpLogCount++;
                    MelonLogger.Warning("Player rocket jump skipped: player locomotion Rigidbody not found.");
                }

                return 0;
            }

            if (playerRb == null)
                return 0;

            // kinematicならAddForceが効かない。ここでは自分をラグドール化したくないので解除しない。
            if (playerRb.isKinematic)
            {
                if (_playerRocketJumpLogCount < 8)
                {
                    _playerRocketJumpLogCount++;
                    MelonLogger.Warning($"Player rocket jump skipped: target Rigidbody is kinematic. rb={GetTransformPath(playerRb.transform)}");
                }

                return 0;
            }

            Vector3 rawDir = playerPos - explosionCenter;

            if (rawDir.sqrMagnitude < 0.0001f)
                rawDir = Vector3.up;

            Vector3 awayDir = rawDir.normalized;

            // 下方向に撃った時ほど上がってほしいので、上方向を強めに混ぜる。
            float centerBelowPlayer = Mathf.Clamp01((playerPos.y - explosionCenter.y) / 1.8f);
            float upwardBias = PlayerRocketJumpUpwardBias + centerBelowPlayer * 0.65f;

            Vector3 launchDir = (awayDir + Vector3.up * upwardBias).normalized;

            float t = Mathf.Clamp01(distance / PlayerRocketJumpRadius);
            float falloff = Mathf.Lerp(1.0f, 0.28f, t);

            float velocityChange = distance < 1.15f
                ? PlayerRocketJumpCloseVelocityChange
                : PlayerRocketJumpVelocityChange * falloff;

            try
            {
                playerRb.WakeUp();

                // 横＋上方向の速度を直接足す。ForceMode.VelocityChangeなので質量に左右されにくい。
                playerRb.AddForce(launchDir * velocityChange, ForceMode.VelocityChange);

                // 横滑りだけで終わらないよう、最低上向き速度を保証。
                Vector3 v = playerRb.velocity;

                if (v.y < PlayerRocketJumpMinUpVelocity)
                {
                    v.y = PlayerRocketJumpMinUpVelocity;
                    playerRb.velocity = v;
                }

                _lastPlayerRocketJumpTime = now;

                if (_playerRocketJumpLogCount < 32)
                {
                    _playerRocketJumpLogCount++;
                    MelonLogger.Msg(
                        $"Player rocket jump applied. rb={GetTransformPath(playerRb.transform)}, " +
                        $"dist={distance:0.00}, velChange={velocityChange:0.00}, dir={FormatVec(launchDir)}, finalVel={FormatVec(playerRb.velocity)}"
                    );
                }

                return 1;
            }
            catch (Exception ex)
            {
                MelonLogger.Warning($"Player rocket jump failed: {ex.Message}");
                return 0;
            }
        }

        private bool TryGetPlayerRocketJumpRigidbody(out Rigidbody playerRb)
        {
            playerRb = null;

            if (_cachedPlayerRocketJumpRigidbody != null)
            {
                try
                {
                    string cachedPath = GetTransformPath(_cachedPlayerRocketJumpRigidbody.transform);

                    if (IsGoodPlayerRocketJumpRigidbodyPath(cachedPath))
                    {
                        playerRb = _cachedPlayerRocketJumpRigidbody;
                        return true;
                    }
                }
                catch
                {
                    _cachedPlayerRocketJumpRigidbody = null;
                }
            }

            Rigidbody[] allRigidbodies;

            try
            {
                allRigidbodies = UnityEngine.Object.FindObjectsOfType<Rigidbody>();
            }
            catch
            {
                return false;
            }

            Rigidbody best = null;
            int bestScore = -1;
            string bestPath = "";

            for (int i = 0; i < allRigidbodies.Length; i++)
            {
                Rigidbody rb = allRigidbodies[i];

                if (rb == null || rb.transform == null)
                    continue;

                string path = GetTransformPath(rb.transform);
                int score = GetPlayerRocketJumpRigidbodyScore(path);

                if (score > bestScore)
                {
                    bestScore = score;
                    best = rb;
                    bestPath = path;
                }
            }

            if (best != null && bestScore >= 40)
            {
                _cachedPlayerRocketJumpRigidbody = best;
                playerRb = best;

                if (_playerRocketJumpLogCount < 8)
                {
                    _playerRocketJumpLogCount++;
                    MelonLogger.Msg($"Player rocket jump Rigidbody selected: score={bestScore}, rb={bestPath}");
                }

                return true;
            }

            return false;
        }

        private static bool IsGoodPlayerRocketJumpRigidbodyPath(string path)
        {
            return GetPlayerRocketJumpRigidbodyScore(path) >= 40;
        }

        private static int GetPlayerRocketJumpRigidbodyScore(string path)
        {
            if (string.IsNullOrEmpty(path))
                return -1;

            string s = path.ToLowerInvariant();

            // 手やコントローラーに力を入れると変な挙動になるので除外。
            if (s.Contains("hand") || s.Contains("controller") || s.Contains("interactphisycsrig") || s.Contains("trackingoffset"))
                return -1;

            // ログで確認済みの本命。
            if (s == "nd-player/locomotion")
                return 120;

            if (s.Contains("nd-player/locomotion") && !s.Contains("righthand") && !s.Contains("lefthand"))
                return 110;

            if (s.Contains("nd-player") && s.Contains("locomotion"))
                return 100;

            if (s.Contains("player") && s.Contains("locomotion"))
                return 90;

            if (s.Contains("xrorigin") || s.Contains("camera rig") || s.Contains("camerarig"))
                return 70;

            if (s.Contains("player") && !s.Contains("charactercontainer"))
                return 60;

            return -1;
        }

        private bool IsLocalPlayerRigidbody(Rigidbody rb)
        {
            if (rb == null)
                return false;

            Vector3 rbCenter = rb.worldCenterOfMass;

            Camera cam = Camera.main;

            if (cam != null)
            {
                Vector3 hmdPos = cam.transform.position;
                float hmdDistance = Vector3.Distance(rbCenter, hmdPos);

                // HMDの極近くのRigidbodyはほぼ自分。ここは名前に関係なく守る。
                if (hmdDistance <= PlayerHmdHardProtectionRadius)
                    return true;

                // CameraRig/Player/XR系の階層に属しているなら広めに守る。
                if (hmdDistance <= PlayerRigKeywordProtectionRadius && IsLikelyPlayerRigTransform(rb.transform))
                    return true;

                Transform camRoot = cam.transform.root;

                if (camRoot != null && camRoot != cam.transform)
                {
                    bool sameRoot = IsChildOf(rb.transform, camRoot);

                    if (sameRoot && hmdDistance <= PlayerRigKeywordProtectionRadius)
                        return true;
                }
            }

            // 右手/左手の極近くのRigidbodyも自分の手・コントローラー・プレイヤー手Colliderの可能性が高い。
            if (TryGetXrNodeWorldPose(XRNode.RightHand, out Vector3 rightHandPos, out _))
            {
                if (Vector3.Distance(rbCenter, rightHandPos) <= PlayerHandHardProtectionRadius)
                    return true;
            }

            if (TryGetXrNodeWorldPose(XRNode.LeftHand, out Vector3 leftHandPos, out _))
            {
                if (Vector3.Distance(rbCenter, leftHandPos) <= PlayerHandHardProtectionRadius)
                    return true;
            }

            return false;
        }

        private static bool IsLikelyPlayerRigTransform(Transform t)
        {
            if (t == null)
                return false;

            string path = GetTransformPath(t).ToLowerInvariant();

            // NPCのHead/Handにも反応しすぎないよう、プレイヤー/VRリグっぽい単語を中心にする。
            return
                path.Contains("player")
                || path.Contains("xr")
                || path.Contains("xrorigin")
                || path.Contains("camera")
                || path.Contains("camera rig")
                || path.Contains("camerarig")
                || path.Contains("tracking")
                || path.Contains("controller")
                || path.Contains("hmd")
                || path.Contains("local")
                || path.Contains("rig");
        }

        private static bool IsChildOf(Transform child, Transform possibleParent)
        {
            if (child == null || possibleParent == null)
                return false;

            Transform current = child;

            while (current != null)
            {
                if (current.GetInstanceID() == possibleParent.GetInstanceID())
                    return true;

                current = current.parent;
            }

            return false;
        }

        private bool TryGetXrNodeWorldPose(XRNode node, out Vector3 worldPos, out Quaternion worldRot)
        {
            worldPos = Vector3.zero;
            worldRot = Quaternion.identity;

            InputDevice device = InputDevices.GetDeviceAtXRNode(node);

            if (!device.isValid)
                return false;

            bool hasPos = device.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 localPos);
            bool hasRot = device.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion localRot);

            if (!hasPos || !hasRot)
                return false;

            Camera cam = Camera.main;
            InputDevice head = InputDevices.GetDeviceAtXRNode(XRNode.Head);

            if (cam != null && head.isValid)
            {
                bool hasHeadPos = head.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 headLocalPos);
                bool hasHeadRot = head.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion headLocalRot);

                if (hasHeadPos && hasHeadRot)
                {
                    Quaternion originWorldRot = cam.transform.rotation * Quaternion.Inverse(headLocalRot);
                    Vector3 originWorldPos = cam.transform.position - (originWorldRot * headLocalPos);

                    worldPos = originWorldPos + (originWorldRot * localPos);
                    worldRot = originWorldRot * localRot;
                    return true;
                }
            }

            if (cam != null)
            {
                worldPos = cam.transform.position + cam.transform.rotation * localPos;
                worldRot = cam.transform.rotation * localRot;
                return true;
            }

            worldPos = localPos;
            worldRot = localRot;
            return true;
        }

        private static bool ContainsRigidbody(List<Rigidbody> list, Rigidbody target)
        {
            if (target == null)
                return false;

            int targetId = target.GetInstanceID();

            for (int i = 0; i < list.Count; i++)
            {
                Rigidbody rb = list[i];

                if (rb == null)
                    continue;

                if (rb.GetInstanceID() == targetId)
                    return true;
            }

            return false;
        }

        private void SpawnMuzzleFlash(Vector3 startPos, Vector3 direction)
        {
            Vector3 flashPos = startPos + direction.normalized * 0.04f;

            SpawnVfxPrimitive(
                PrimitiveType.Sphere,
                "RocketLauncher_MuzzleFlash",
                flashPos,
                Quaternion.identity,
                Vector3.one * 0.08f,
                Vector3.one * 0.32f,
                direction.normalized * 0.8f,
                0.0f,
                new Color(1f, 0.85f, 0.2f, 0.95f),
                new Color(1f, 0.15f, 0.0f, 0.0f),
                0.09f
            );

            for (int i = 0; i < 6; i++)
            {
                Vector3 sparkDir = (direction.normalized + RandomUnitVector() * 0.55f).normalized;

                SpawnVfxPrimitive(
                    PrimitiveType.Cube,
                    "RocketLauncher_MuzzleSpark",
                    flashPos,
                    Quaternion.LookRotation(sparkDir, Vector3.up),
                    Vector3.one * 0.025f,
                    Vector3.one * 0.008f,
                    sparkDir * NextFloat(1.0f, 2.8f),
                    0.3f,
                    new Color(1f, 0.9f, 0.2f, 1f),
                    new Color(1f, 0.25f, 0.0f, 0.0f),
                    NextFloat(0.10f, 0.22f)
                );
            }
        }

        private void SpawnExplosionVfx(Vector3 center)
        {
            // 強い白黄フラッシュ
            SpawnVfxPrimitive(
                PrimitiveType.Sphere,
                "RocketLauncher_ExplosionFlash",
                center,
                Quaternion.identity,
                Vector3.one * 0.25f,
                Vector3.one * 2.2f,
                Vector3.zero,
                0.0f,
                new Color(1f, 0.95f, 0.55f, 0.95f),
                new Color(1f, 0.15f, 0.0f, 0.0f),
                0.16f
            );

            // 火球
            SpawnVfxPrimitive(
                PrimitiveType.Sphere,
                "RocketLauncher_Fireball",
                center,
                Quaternion.identity,
                Vector3.one * 0.55f,
                Vector3.one * 3.1f,
                Vector3.up * 0.35f,
                0.0f,
                new Color(1f, 0.35f, 0.02f, 0.80f),
                new Color(0.45f, 0.04f, 0.0f, 0.0f),
                0.35f
            );

            // 地面方向にも見えやすい薄い衝撃波。球をつぶして円盤っぽくする。
            SpawnVfxPrimitive(
                PrimitiveType.Sphere,
                "RocketLauncher_Shockwave",
                center + Vector3.up * 0.02f,
                Quaternion.identity,
                new Vector3(0.45f, 0.04f, 0.45f),
                new Vector3(ExplosionRadius * 2.2f, 0.04f, ExplosionRadius * 2.2f),
                Vector3.zero,
                0.0f,
                new Color(1f, 0.8f, 0.22f, 0.55f),
                new Color(1f, 0.45f, 0.05f, 0.0f),
                0.28f
            );

            // 煙。グレーの球を上へ流す。
            for (int i = 0; i < 9; i++)
            {
                Vector3 dir = RandomUnitVector();
                dir.y = Mathf.Abs(dir.y) * 0.45f + 0.25f;
                dir.Normalize();

                Vector3 pos = center + dir * NextFloat(0.05f, 0.45f);

                SpawnVfxPrimitive(
                    PrimitiveType.Sphere,
                    "RocketLauncher_Smoke",
                    pos,
                    Quaternion.identity,
                    Vector3.one * NextFloat(0.18f, 0.42f),
                    Vector3.one * NextFloat(0.75f, 1.45f),
                    dir * NextFloat(0.6f, 1.8f) + Vector3.up * NextFloat(0.3f, 1.0f),
                    -0.15f,
                    new Color(0.28f, 0.28f, 0.28f, 0.45f),
                    new Color(0.08f, 0.08f, 0.08f, 0.0f),
                    NextFloat(0.85f, 1.35f)
                );
            }

            // 火花・破片っぽい点。
            for (int i = 0; i < 24; i++)
            {
                Vector3 dir = RandomUnitVector();
                if (dir.y < -0.25f)
                    dir.y = -0.25f;

                dir.Normalize();

                SpawnVfxPrimitive(
                    i % 3 == 0 ? PrimitiveType.Cube : PrimitiveType.Sphere,
                    "RocketLauncher_Spark",
                    center + dir * 0.08f,
                    Quaternion.LookRotation(dir, Vector3.up),
                    Vector3.one * NextFloat(0.025f, 0.065f),
                    Vector3.one * NextFloat(0.005f, 0.018f),
                    dir * NextFloat(3.0f, 8.5f) + Vector3.up * NextFloat(0.2f, 2.2f),
                    4.5f,
                    new Color(1f, 0.78f, 0.18f, 1f),
                    new Color(0.75f, 0.05f, 0.0f, 0.0f),
                    NextFloat(0.25f, 0.62f)
                );
            }
        }

        private void SpawnVfxPrimitive(
            PrimitiveType primitiveType,
            string name,
            Vector3 position,
            Quaternion rotation,
            Vector3 startScale,
            Vector3 endScale,
            Vector3 velocity,
            float gravity,
            Color startColor,
            Color endColor,
            float lifeTime
        )
        {
            GameObject go = GameObject.CreatePrimitive(primitiveType);
            go.name = name;
            SetLayerRecursive(go, IgnoreRaycastLayer);
            go.transform.position = position;
            go.transform.rotation = rotation;
            go.transform.localScale = startScale;

            RemoveCollider(go);

            Renderer renderer = go.GetComponent<Renderer>();

            if (renderer != null)
            {
                Material mat = CreateVisibleMaterial(startColor, 1.2f, null);
                MakeMaterialTransparent(mat);
                renderer.material = mat;
                renderer.enabled = true;
            }

            UnityEngine.Object.DontDestroyOnLoad(go);

            _vfxObjects.Add(new VfxObject(
                go,
                renderer,
                Time.time,
                lifeTime,
                startScale,
                endScale,
                velocity,
                gravity,
                startColor,
                endColor
            ));
        }

        private void UpdateVfxObjects()
        {
            if (_vfxObjects.Count == 0)
                return;

            float now = Time.time;
            float dt = Time.deltaTime;

            for (int i = _vfxObjects.Count - 1; i >= 0; i--)
            {
                VfxObject vfx = _vfxObjects[i];

                if (vfx.GameObject == null)
                {
                    _vfxObjects.RemoveAt(i);
                    continue;
                }

                float age = now - vfx.SpawnTime;
                float t = vfx.LifeTime <= 0.0001f ? 1f : Mathf.Clamp01(age / vfx.LifeTime);

                if (t >= 1f)
                {
                    UnityEngine.Object.Destroy(vfx.GameObject);
                    _vfxObjects.RemoveAt(i);
                    continue;
                }

                vfx.Velocity += Vector3.down * vfx.Gravity * dt;
                vfx.GameObject.transform.position += vfx.Velocity * dt;
                vfx.GameObject.transform.localScale = Vector3.Lerp(vfx.StartScale, vfx.EndScale, EaseOutCubic(t));

                if (vfx.Renderer != null && vfx.Renderer.material != null)
                {
                    Color c = Color.Lerp(vfx.StartColor, vfx.EndColor, t);

                    if (vfx.Renderer.material.HasProperty("_BaseColor"))
                        vfx.Renderer.material.SetColor("_BaseColor", c);

                    if (vfx.Renderer.material.HasProperty("_Color"))
                        vfx.Renderer.material.SetColor("_Color", c);

                    if (vfx.Renderer.material.HasProperty("_EmissionColor"))
                        vfx.Renderer.material.SetColor("_EmissionColor", c * 1.5f);
                }
            }
        }

        private void EnsureAudioClips()
        {
            try
            {
                if (_fireClip == null)
                    _fireClip = LoadAudioClipFromBundle("Fire", FireAudioKeywords);

                if (_explosionClip == null)
                    _explosionClip = LoadAudioClipFromBundle("Explosion", ExplosionAudioKeywords);

                if (_fireClip != null && _explosionClip != null)
                {
                    MelonLogger.Msg(
                        $"Audio clips ready. fire='{_fireClip.name}', fireLen={_fireClip.length:0.000}, " +
                        $"explosion='{_explosionClip.name}', explosionLen={_explosionClip.length:0.000}"
                    );
                }
            }
            catch (Exception ex)
            {
                MelonLogger.Warning($"Failed to load audio clips from AssetBundle: {ex}");
            }
        }

        private AudioClip LoadAudioClipFromBundle(string labelForLog, string[] keywords)
        {
            if (!TryLoadAssetBundle())
                return null;

            if (_assetNames == null || _assetNames.Length == 0)
            {
                MelonLogger.Warning($"{labelForLog} audio: AssetBundle has no asset names.");
                return null;
            }

            for (int i = 0; i < _assetNames.Length; i++)
            {
                string name = _assetNames[i];

                if (string.IsNullOrEmpty(name))
                    continue;

                string lower = name.ToLowerInvariant();

                bool looksLikeAudio =
                    lower.EndsWith(".wav")
                    || lower.EndsWith(".mp3")
                    || lower.EndsWith(".ogg")
                    || lower.EndsWith(".aif")
                    || lower.EndsWith(".aiff");

                if (!looksLikeAudio)
                    continue;

                bool keywordMatched = false;

                for (int k = 0; k < keywords.Length; k++)
                {
                    string keyword = keywords[k];

                    if (!string.IsNullOrEmpty(keyword) && lower.Contains(keyword.ToLowerInvariant()))
                    {
                        keywordMatched = true;
                        break;
                    }
                }

                if (!keywordMatched)
                    continue;

                MelonLogger.Msg($"{labelForLog} audio: trying LoadAsset<AudioClip> by discovered name: {name}");

                try
                {
                    AudioClip clip = _assetBundle.LoadAsset<AudioClip>(name);

                    if (clip == null)
                    {
                        MelonLogger.Warning($"{labelForLog} audio: LoadAsset returned null for {name}");
                        continue;
                    }

                    try
                    {
                        clip.LoadAudioData();
                    }
                    catch (Exception loadEx)
                    {
                        MelonLogger.Warning($"{labelForLog} audio: LoadAudioData threw exception but continuing: {loadEx.Message}");
                    }

                    UnityEngine.Object.DontDestroyOnLoad(clip);
                    MelonLogger.Msg($"{labelForLog} audio loaded: name={clip.name}, length={clip.length:0.000}, channels={clip.channels}, frequency={clip.frequency}");
                    return clip;
                }
                catch (Exception ex)
                {
                    MelonLogger.Warning($"{labelForLog} audio: LoadAsset<AudioClip> threw exception for {name}: {ex}");
                }
            }

            MelonLogger.Warning($"{labelForLog} audio clip not found in AssetBundle. Check file name and bundle asset names.");
            return null;
        }

        private void PlayFireSound(Vector3 position)
        {
            EnsureAudioClips();

            if (_fireClip == null)
                return;

            PlayClipAt(position, _fireClip, FireSoundVolume, "RocketLauncher_FireSound");
        }

        private void PlayExplosionSound(Vector3 position)
        {
            EnsureAudioClips();

            if (_explosionClip == null)
                return;

            PlayClipAt(position, _explosionClip, ExplosionSoundVolume, "RocketLauncher_ExplosionSound");
        }

        private void PlayClipAt(Vector3 position, AudioClip clip, float volume, string name)
        {
            try
            {
                GameObject go = new GameObject(name);
                go.transform.position = position;
                UnityEngine.Object.DontDestroyOnLoad(go);

                AudioSource source = go.AddComponent<AudioSource>();
                source.clip = clip;
                source.volume = volume;
                source.spatialBlend = 0.0f;
                source.minDistance = AudioMinDistance;
                source.maxDistance = AudioMaxDistance;
                source.rolloffMode = AudioRolloffMode.Linear;
                source.playOnAwake = false;
                source.Play();
                MelonLogger.Msg($"Played sound: {name}, clip={clip.name}, volume={volume:0.00}, length={clip.length:0.000}");

                _hitMarkers.Add(new TimedMarker(go, Time.time, clip.length + 0.25f));
            }
            catch (Exception ex)
            {
                MelonLogger.Warning($"Failed to play sound '{name}': {ex}");
            }
        }

        private Vector3 RandomUnitVector()
        {
            float x = NextFloat(-1f, 1f);
            float y = NextFloat(-1f, 1f);
            float z = NextFloat(-1f, 1f);

            Vector3 v = new Vector3(x, y, z);

            if (v.sqrMagnitude < 0.0001f)
                return Vector3.up;

            return v.normalized;
        }

        private float NextFloat(float min, float max)
        {
            return min + (float)_random.NextDouble() * (max - min);
        }

        private static float EaseOutCubic(float t)
        {
            t = Mathf.Clamp01(t);
            float inv = 1f - t;
            return 1f - inv * inv * inv;
        }

        private void SpawnHitMarker(Vector3 hitPoint, Vector3 hitNormal)
        {
            GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            marker.name = "RocketLauncher_RedHitMarker";
            marker.transform.position = hitPoint + hitNormal.normalized * 0.03f;
            marker.transform.localScale = Vector3.one * 0.18f;
            RemoveCollider(marker);
            ApplyVisibleMaterial(marker, new Color(1f, 0f, 0f, 1f), 4f);
            UnityEngine.Object.DontDestroyOnLoad(marker);

            _hitMarkers.Add(new TimedMarker(marker, Time.time, HitMarkerLifeTime));
        }

        private void SpawnExplosionDebugMarker(Vector3 center)
        {
            GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            marker.name = "RocketLauncher_OrangeExplosionMarker";
            marker.transform.position = center;
            marker.transform.localScale = Vector3.one * (ExplosionRadius * 2f);
            RemoveCollider(marker);
            ApplyVisibleMaterial(marker, new Color(1f, 0.35f, 0f, 0.35f), 2f);
            TryMakeMaterialTransparent(marker, 0.35f);
            UnityEngine.Object.DontDestroyOnLoad(marker);

            _hitMarkers.Add(new TimedMarker(marker, Time.time, ExplosionMarkerLifeTime));
        }

        private void UpdateHitMarkers()
        {
            if (_hitMarkers.Count == 0)
                return;

            float now = Time.time;

            for (int i = _hitMarkers.Count - 1; i >= 0; i--)
            {
                TimedMarker marker = _hitMarkers[i];

                if (marker.GameObject == null)
                {
                    _hitMarkers.RemoveAt(i);
                    continue;
                }

                if (now - marker.SpawnTime > marker.LifeTime)
                {
                    UnityEngine.Object.Destroy(marker.GameObject);
                    _hitMarkers.RemoveAt(i);
                }
            }
        }

        private bool TryGetRightHandWorldPose(out Vector3 worldPos, out Quaternion worldRot)
        {
            worldPos = Vector3.zero;
            worldRot = Quaternion.identity;

            InputDevice rightHand = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);

            if (!rightHand.isValid)
                return false;

            bool hasHandPos = rightHand.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 handLocalPos);
            bool hasHandRot = rightHand.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion handLocalRot);

            if (!hasHandPos || !hasHandRot)
                return false;

            Camera cam = Camera.main;
            InputDevice head = InputDevices.GetDeviceAtXRNode(XRNode.Head);

            if (cam != null && head.isValid)
            {
                bool hasHeadPos = head.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 headLocalPos);
                bool hasHeadRot = head.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion headLocalRot);

                if (hasHeadPos && hasHeadRot)
                {
                    Quaternion originWorldRot = cam.transform.rotation * Quaternion.Inverse(headLocalRot);
                    Vector3 originWorldPos = cam.transform.position - (originWorldRot * headLocalPos);

                    worldPos = originWorldPos + (originWorldRot * handLocalPos);
                    worldRot = originWorldRot * handLocalRot;
                    return true;
                }
            }

            if (cam != null)
            {
                worldPos = cam.transform.position + cam.transform.forward * 0.6f + cam.transform.right * 0.2f - cam.transform.up * 0.1f;
                worldRot = cam.transform.rotation;
                return true;
            }

            worldPos = handLocalPos;
            worldRot = handLocalRot;
            return true;
        }

        private int CountAndEnableRenderers(GameObject root)
        {
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);

            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null)
                    renderers[i].enabled = true;
            }

            if (renderers.Length == 0)
                MelonLogger.Warning($"{root.name} has ZERO Renderers.");

            return renderers.Length;
        }

        private int ForceVisibleMaterialsRecursive(GameObject root, Color color, float emissionMultiplier)
        {
            if (root == null)
                return 0;

            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);

            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];

                if (r == null)
                    continue;

                r.enabled = true;

                Material[] oldMaterials = null;
                int materialCount = 1;

                try
                {
                    oldMaterials = r.materials;
                    if (oldMaterials != null && oldMaterials.Length > 0)
                        materialCount = oldMaterials.Length;
                }
                catch
                {
                    materialCount = 1;
                }

                Material[] newMaterials = new Material[materialCount];

                for (int m = 0; m < materialCount; m++)
                {
                    Texture mainTex = null;

                    if (TryPreserveOriginalTexture && oldMaterials != null && m < oldMaterials.Length && oldMaterials[m] != null)
                    {
                        mainTex = TryGetMainTexture(oldMaterials[m]);
                    }

                    newMaterials[m] = CreateVisibleMaterial(color, emissionMultiplier, mainTex);
                }

                r.materials = newMaterials;
            }

            if (renderers.Length == 0)
            {
                MelonLogger.Warning($"{root.name} has ZERO Renderers. The prefab may not contain a visible model.");
            }

            return renderers.Length;
        }

        private static Texture TryGetMainTexture(Material mat)
        {
            if (mat == null)
                return null;

            try
            {
                if (mat.HasProperty("_BaseMap"))
                {
                    Texture t = mat.GetTexture("_BaseMap");
                    if (t != null)
                        return t;
                }

                if (mat.HasProperty("_MainTex"))
                {
                    Texture t = mat.GetTexture("_MainTex");
                    if (t != null)
                        return t;
                }
            }
            catch
            {
                return null;
            }

            return null;
        }

        private void RemovePhysicsComponentsRecursive(GameObject root)
        {
            if (root == null)
                return;

            Collider[] colliders = root.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++)
            {
                if (colliders[i] != null)
                    colliders[i].enabled = false;

                UnityEngine.Object.Destroy(colliders[i]);
            }

            Rigidbody[] rigidbodies = root.GetComponentsInChildren<Rigidbody>(true);
            for (int i = 0; i < rigidbodies.Length; i++)
            {
                UnityEngine.Object.Destroy(rigidbodies[i]);
            }
        }

        private static Transform FindChildRecursive(Transform root, string targetName)
        {
            if (root == null)
                return null;

            if (root.name == targetName)
                return root;

            int childCount = root.childCount;

            for (int i = 0; i < childCount; i++)
            {
                Transform child = root.GetChild(i);
                Transform found = FindChildRecursive(child, targetName);

                if (found != null)
                    return found;
            }

            return null;
        }

        private static string GetTransformPath(Transform t)
        {
            if (t == null)
                return "null";

            string path = t.name;
            Transform current = t.parent;

            while (current != null)
            {
                path = current.name + "/" + path;
                current = current.parent;
            }

            return path;
        }

        private static void RemoveCollider(GameObject go)
        {
            Collider col = go.GetComponent<Collider>();

            if (col != null)
            {
                col.enabled = false;
                UnityEngine.Object.Destroy(col);
            }
        }

        private static void SetLayerRecursive(GameObject root, int layer)
        {
            if (root == null)
                return;

            root.layer = layer;

            Transform t = root.transform;
            int childCount = t.childCount;

            for (int i = 0; i < childCount; i++)
            {
                Transform child = t.GetChild(i);

                if (child != null)
                    SetLayerRecursive(child.gameObject, layer);
            }
        }

        private static Material CreateVisibleMaterial(Color color, float emissionMultiplier, Texture mainTexture)
        {
            Shader shader =
                Shader.Find("Universal Render Pipeline/Unlit") ??
                Shader.Find("Unlit/Texture") ??
                Shader.Find("Unlit/Color") ??
                Shader.Find("Sprites/Default") ??
                Shader.Find("Standard");

            Material mat = shader != null
                ? new Material(shader)
                : new Material(Shader.Find("Standard"));

            if (mat.HasProperty("_BaseColor"))
                mat.SetColor("_BaseColor", color);

            if (mat.HasProperty("_Color"))
                mat.SetColor("_Color", color);

            if (mainTexture != null)
            {
                if (mat.HasProperty("_BaseMap"))
                    mat.SetTexture("_BaseMap", mainTexture);

                if (mat.HasProperty("_MainTex"))
                    mat.SetTexture("_MainTex", mainTexture);
            }

            if (mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", color * emissionMultiplier);
            }

            return mat;
        }

        private static void ApplyVisibleMaterial(GameObject go, Color color, float emissionMultiplier)
        {
            Renderer renderer = go.GetComponent<Renderer>();

            if (renderer == null)
                return;

            renderer.material = CreateVisibleMaterial(color, emissionMultiplier, null);
            renderer.enabled = true;
        }

        private static void MakeMaterialTransparent(Material mat)
        {
            if (mat == null)
                return;

            if (mat.HasProperty("_Surface"))
                mat.SetFloat("_Surface", 1f);

            if (mat.HasProperty("_Blend"))
                mat.SetFloat("_Blend", 0f);

            mat.renderQueue = 3000;
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.EnableKeyword("_ALPHABLEND_ON");
        }

        private static void TryMakeMaterialTransparent(GameObject go, float alpha)
        {
            Renderer renderer = go.GetComponent<Renderer>();

            if (renderer == null || renderer.material == null)
                return;

            Material mat = renderer.material;
            Color color = new Color(1f, 0.35f, 0f, alpha);

            if (mat.HasProperty("_BaseColor"))
                mat.SetColor("_BaseColor", color);

            if (mat.HasProperty("_Color"))
                mat.SetColor("_Color", color);

            if (mat.HasProperty("_Surface"))
                mat.SetFloat("_Surface", 1f);

            if (mat.HasProperty("_Blend"))
                mat.SetFloat("_Blend", 0f);

            mat.renderQueue = 3000;
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.EnableKeyword("_ALPHABLEND_ON");
        }

        private static string FormatVec(Vector3 v)
        {
            return $"({v.x:0.000}, {v.y:0.000}, {v.z:0.000})";
        }

        private sealed class ProjectileState
        {
            public readonly GameObject GameObject;
            public readonly Vector3 Direction;
            public readonly float SpawnTime;
            public Vector3 PreviousPosition;

            public ProjectileState(GameObject gameObject, Vector3 direction, float spawnTime, Vector3 previousPosition)
            {
                GameObject = gameObject;
                Direction = direction;
                SpawnTime = spawnTime;
                PreviousPosition = previousPosition;
            }
        }

        private sealed class VfxObject
        {
            public readonly GameObject GameObject;
            public readonly Renderer Renderer;
            public readonly float SpawnTime;
            public readonly float LifeTime;
            public readonly Vector3 StartScale;
            public readonly Vector3 EndScale;
            public Vector3 Velocity;
            public readonly float Gravity;
            public readonly Color StartColor;
            public readonly Color EndColor;

            public VfxObject(
                GameObject gameObject,
                Renderer renderer,
                float spawnTime,
                float lifeTime,
                Vector3 startScale,
                Vector3 endScale,
                Vector3 velocity,
                float gravity,
                Color startColor,
                Color endColor
            )
            {
                GameObject = gameObject;
                Renderer = renderer;
                SpawnTime = spawnTime;
                LifeTime = lifeTime;
                StartScale = startScale;
                EndScale = endScale;
                Velocity = velocity;
                Gravity = gravity;
                StartColor = startColor;
                EndColor = endColor;
            }
        }

        private sealed class TimedMarker
        {
            public readonly GameObject GameObject;
            public readonly float SpawnTime;
            public readonly float LifeTime;

            public TimedMarker(GameObject gameObject, float spawnTime, float lifeTime)
            {
                GameObject = gameObject;
                SpawnTime = spawnTime;
                LifeTime = lifeTime;
            }
        }
    }
}







