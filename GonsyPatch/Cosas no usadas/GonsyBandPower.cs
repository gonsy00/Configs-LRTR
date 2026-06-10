// GonsyPatch - GonsyBandPower.cs
//
// Plugin de Harmony que intercepta el cálculo de consumo eléctrico de RealAntennas
// y aplica multiplicadores por banda de frecuencia definidos en:
//   GameData/GonsyPatch/RealantennasPatch/05_Band_Power_Multipliers.cfg
//
// ============================================================================
// CADENA COMPLETA DE CÁLCULO DE POTENCIA
// ============================================================================
//
// RealAntennas internamente:
//   PowerDrawLinear (mW) = LinearScale(TxPower_dBm) / PowerEfficiency
//   packetResourceCost   = PowerDrawLinear * packetInterval * 1e-6   [EC/paquete]
//
// Sin Kerbalism (RealAntennas gestiona el EC directamente):
//   EC activo  = PowerDrawLinear * 1e-6                              [EC/s]
//   EC idle    = IdlePowerDraw                                        [EC/s]
//
// Con Kerbalism (Settings.cfg: TransmitterActiveEcFactor / TransmitterPassiveEcFactor):
//   EC activo  = packetResourceCost / packetInterval * kerbActive
//              = PowerDrawLinear * 1e-6 * kerbActive                 [EC/s]
//   EC idle    = packetResourceCost / packetInterval * kerbIdle
//              = PowerDrawLinear * 1e-6 * kerbIdle                   [EC/s]
//   NOTA: Con Kerbalism, IdlePowerDraw es IGNORADO. Idle y activo
//         derivan ambos de PowerDrawLinear (via packetResourceCost).
//
// ============================================================================
// LO QUE HACE ESTE PLUGIN
// ============================================================================
//
// Lee kerbMultiActive y kerbMultiIdle del cfg de Kerbalism (defecto: 1.0 cada uno).
//
// Parche en PowerDrawLinear:
//   __result = original * PowerMultiplier[banda] / kerbMultiActive
//
//   → Sin Kerbalism: EC activo = original * PowerMultiplier * 1e-6       ✓
//   → Con Kerbalism: EC activo = original * PowerMultiplier/kerb * kerb * 1e-6
//                              = original * PowerMultiplier * 1e-6        ✓
//   El PowerMultiplier del cfg representa la razón final real en ambos casos.
//
// Parche en IdlePowerDraw:
//   __result = original * IdlePowerMultiplier[banda] / kerbMultiIdle
//
//   → Sin Kerbalism: EC idle = original * IdlePowerMultiplier              ✓
//   → Con Kerbalism: IdlePowerDraw es ignorado; idle se deriva de
//                    PowerDrawLinear (ver arriba). IdlePowerMultiplier
//                    no tiene efecto adicional con Kerbalism instalado.     ✗ (limitación conocida)
//
// ============================================================================
// COMPILACIÓN
// ============================================================================
//
// Ejecuta compile_plugin.ps1 desde PowerShell en esta carpeta.
// SALIDA: GameData/GonsyPatch/RealantennasPatch/Plugins/GonsyBandPower.dll

using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace GonsyPatch
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class BandPowerLoader : MonoBehaviour
    {
        // Multiplicadores de banda (del cfg 05_Band_Power_Multipliers.cfg)
        internal static readonly Dictionary<string, float> ActiveMult =
            new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        internal static readonly Dictionary<string, float> IdleMult =
            new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

        // Factores de Kerbalism (de KerbalismConfig/Settings.cfg, defecto 1.0)
        internal static float KerbMultiActive = 1.0f;
        internal static float KerbMultiIdle   = 1.0f;

        void Awake()
        {
            DontDestroyOnLoad(gameObject);
            LoadConfig();

            Harmony harmony = new Harmony("com.gonsypatch.bandpower");
            harmony.PatchAll(Assembly.GetExecutingAssembly());

            // Confirmar qué métodos quedaron parcheados
            List<string> patched = new List<string>();
            foreach (MethodBase m in Harmony.GetAllPatchedMethods())
                patched.Add(m.DeclaringType.Name + "." + m.Name);
            if (patched.Count > 0)
                Debug.Log("[GonsyPatch BandPower] Harmony parcheó: " + string.Join(", ", patched.ToArray()));
            else
                Debug.LogWarning("[GonsyPatch BandPower] Harmony no parcheó ningún método. Comprueba que RealAntennas esté cargado.");
        }

        static void LoadConfig()
        {
            LoadBandMultipliers();
            LoadKerbalismFactors();
        }

        static void LoadBandMultipliers()
        {
            // Defaults para todas las bandas conocidas (incluyendo posibles bandas extras)
            string[] defaultBands = new string[] { "VHF", "UHF", "L", "S", "C", "X", "K", "Ku", "Ka" };
            foreach (string b in defaultBands)
            {
                ActiveMult[b] = 1.0f;
                IdleMult[b]   = 1.0f;
            }

            ConfigNode[] nodes = GameDatabase.Instance.GetConfigNodes("GonsyBandPowerConfig");
            if (nodes.Length == 0)
            {
                Debug.LogWarning("[GonsyPatch BandPower] GonsyBandPowerConfig no encontrado. Todos los multiplicadores = 1.0");
                return;
            }

            foreach (ConfigNode root in nodes)
            {
                foreach (ConfigNode band in root.GetNodes("Band"))
                {
                    string name = band.GetValue("name");
                    if (string.IsNullOrEmpty(name)) continue;

                    float pm;
                    if (float.TryParse(band.GetValue("PowerMultiplier"),
                            System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture,
                            out pm) && pm > 0f)
                        ActiveMult[name] = pm;

                    float im;
                    if (float.TryParse(band.GetValue("IdlePowerMultiplier"),
                            System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture,
                            out im) && im > 0f)
                        IdleMult[name] = im;
                }
            }

            Debug.Log("[GonsyPatch BandPower] Multiplicadores de banda cargados: " +
                      string.Join(", ", new List<string>(ActiveMult.Keys).ToArray()));
        }

        static void LoadKerbalismFactors()
        {
            // Lee TransmitterActiveEcFactor y TransmitterPassiveEcFactor del nodo
            // raíz "Kerbalism" que KerbalismConfig/Settings.cfg define.
            // Si no existe (Kerbalism no instalado), los factores quedan en 1.0
            // y el parche no tiene efecto de corrección Kerbalism.
            ConfigNode[] kNodes = GameDatabase.Instance.GetConfigNodes("Kerbalism");
            foreach (ConfigNode node in kNodes)
            {
                float active;
                if (float.TryParse(node.GetValue("TransmitterActiveEcFactor"),
                        System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture,
                        out active) && active > 0f)
                    KerbMultiActive = active;

                float passive;
                if (float.TryParse(node.GetValue("TransmitterPassiveEcFactor"),
                        System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture,
                        out passive) && passive > 0f)
                    KerbMultiIdle = passive;
            }

            if (KerbMultiActive != 1.0f || KerbMultiIdle != 1.0f)
                Debug.Log("[GonsyPatch BandPower] Factores Kerbalism detectados: " +
                          "activo=" + KerbMultiActive + "  idle=" + KerbMultiIdle +
                          "  (se pre-cancelan para que PowerMultiplier = razón final real)");
            else
                Debug.Log("[GonsyPatch BandPower] Kerbalism no detectado o factores = 1.0. Sin corrección Kerbalism.");
        }
    }

    // -------------------------------------------------------------------------
    // Helper: extrae nombre de banda, TxPower y PowerEfficiency de una instancia
    // RealAntenna via reflexión
    // -------------------------------------------------------------------------
    static class BandHelper
    {
        static FieldInfo    _rfBandField;
        static FieldInfo    _nameField;
        static PropertyInfo _txPowerProp;
        static PropertyInfo _powerEffProp;

        internal static string GetBandName(object raInstance)
        {
            if (raInstance == null) return null;
            try
            {
                if (_rfBandField == null)
                    _rfBandField = AccessTools.Field(raInstance.GetType(), "RFBand");
                if (_rfBandField == null) return null;

                var rfBand = _rfBandField.GetValue(raInstance);
                if (rfBand == null) return null;

                if (_nameField == null)
                    _nameField = AccessTools.Field(rfBand.GetType(), "name");
                if (_nameField == null) return null;

                return _nameField.GetValue(rfBand) as string;
            }
            catch { return null; }
        }

        internal static float GetTxPower(object raInstance)
        {
            try
            {
                if (_txPowerProp == null)
                    _txPowerProp = AccessTools.Property(raInstance.GetType(), "TxPower");
                if (_txPowerProp == null) return float.NaN;
                return (float)_txPowerProp.GetValue(raInstance, null);
            }
            catch { return float.NaN; }
        }

        internal static float GetPowerEff(object raInstance)
        {
            try
            {
                if (_powerEffProp == null)
                    _powerEffProp = AccessTools.Property(raInstance.GetType(), "PowerEfficiency");
                if (_powerEffProp == null) return float.NaN;
                return (float)_powerEffProp.GetValue(raInstance, null);
            }
            catch { return float.NaN; }
        }

        static FieldInfo _raAntennaField;
        static FieldInfo _txPowerModuleField;

        internal static object GetRAAntenna(object moduleInstance)
        {
            if (moduleInstance == null) return null;
            try
            {
                if (_raAntennaField == null)
                    _raAntennaField = AccessTools.Field(moduleInstance.GetType(), "RAAntenna");
                return _raAntennaField == null ? null : _raAntennaField.GetValue(moduleInstance);
            }
            catch { return null; }
        }

        internal static string GetBandNameFromModule(object moduleInstance)
        {
            return GetBandName(GetRAAntenna(moduleInstance));
        }

        internal static float GetTxPowerFromModule(object moduleInstance)
        {
            try
            {
                if (_txPowerModuleField == null)
                    _txPowerModuleField = AccessTools.Field(moduleInstance.GetType(), "TxPower");
                if (_txPowerModuleField == null) return float.NaN;
                return (float)_txPowerModuleField.GetValue(moduleInstance);
            }
            catch { return float.NaN; }
        }
    }

    // -------------------------------------------------------------------------
    // Parche 1: PowerDrawLinear  (potencia activa al transmitir)
    //
    // Fórmula: resultado = original * PowerMultiplier[banda] / KerbMultiActive
    //
    // Sin Kerbalism: EC activo = resultado * 1e-6 = original * mult * 1e-6
    // Con Kerbalism: EC activo = resultado * KerbMultiActive * 1e-6
    //                          = original * mult * 1e-6  (Kerbalism cancela la división)
    //
    // También controla el EC idle con Kerbalism, ya que Kerbalism usa
    // packetResourceCost (derivado de PowerDrawLinear) para ambos modos.
    // -------------------------------------------------------------------------
    [HarmonyPatch]
    static class PatchPowerDrawLinear
    {
        // Clave: hash de instancia → (última TxPower logueada, última banda logueada)
        static readonly Dictionary<int, float>  _lastTx   = new Dictionary<int, float>();
        static readonly Dictionary<int, string> _lastBand = new Dictionary<int, string>();

        static MethodBase TargetMethod()
        {
            Type t = AccessTools.TypeByName("RealAntenna");
            if (t == null) t = AccessTools.TypeByName("RealAntennas.RealAntenna");
            if (t == null) t = AccessTools.TypeByName("Antenna.RealAntenna");
            if (t == null)
            {
                Debug.LogError("[GonsyPatch BandPower] Tipo RealAntenna no encontrado. PowerDrawLinear no parcheado.");
                return null;
            }
            MethodBase method = AccessTools.PropertyGetter(t, "PowerDrawLinear");
            if (method == null)
                Debug.LogError("[GonsyPatch BandPower] Propiedad PowerDrawLinear no encontrada en " + t.FullName);
            else
                Debug.Log("[GonsyPatch BandPower] Preparando parche en " + t.FullName + ".PowerDrawLinear");
            return method;
        }

        static void Postfix(object __instance, ref float __result)
        {
            string band = BandHelper.GetBandName(__instance);
            float m;
            if (band == null || !BandPowerLoader.ActiveMult.TryGetValue(band, out m))
                return;

            float original = __result;
            __result = __result * m / BandPowerLoader.KerbMultiActive;

            // --- Logger de diagnóstico: solo cuando TxPower o banda cambian ---
            int    key    = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(__instance);
            float  txPow  = BandHelper.GetTxPower(__instance);
            float  eff    = BandHelper.GetPowerEff(__instance);

            float  lastTx;
            string lastBand;
            bool txChanged   = !_lastTx.TryGetValue(key, out lastTx)     || Math.Abs(lastTx - txPow) > 0.05f;
            bool bandChanged = !_lastBand.TryGetValue(key, out lastBand) || lastBand != band;

            if (txChanged || bandChanged)
            {
                _lastTx[key]   = txPow;
                _lastBand[key] = band;

                // Fórmulas de EC/s efectivo (KerbMultiActive cancela con la división del parche):
                //   activo = original * m * 1e-6
                //   idle   = original * m * 1e-6 * (KerbMultiIdle / KerbMultiActive)
                float ecActive = original * m * 1e-6f;
                float ecIdle   = original * m * 1e-6f * (BandPowerLoader.KerbMultiIdle / BandPowerLoader.KerbMultiActive);

                // Valor RA puro (sin parche) para comparar
                float ecRawActive = original * 1e-6f * BandPowerLoader.KerbMultiActive;

                Debug.Log(string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "[GonsyPatch DIAG] ══════════════════════════════════════\n" +
                    "  Instancia   : #{0}  Banda={1}  TxPower={2:F1} dBm\n" +
                    "  PowerEff    : {3:F4}  (nivel tecnológico)\n" +
                    "  RA base     : {4:F4} mW  →  EC/s sin parche = {5:F7} EC/s\n" +
                    "  Mult banda  : {6}  (de 05_Band_Power_Multipliers.cfg)\n" +
                    "  RA parchado : {7:F4} mW  (resultado tras parche)\n" +
                    "  ──── Lo que verás en el juego ────\n" +
                    "  EC/s ACTIVO : {8:F7} EC/s  ← tanto RA puro como Kerbalism\n" +
                    "  EC/s IDLE   : {9:F7} EC/s  ← (solo Kerbalism; RA usa IdlePowerDraw)\n" +
                    "  KerbActive={10}  KerbIdle={11}",
                    key, band, txPow,
                    eff,
                    original, ecRawActive,
                    m,
                    __result,
                    ecActive,
                    ecIdle,
                    BandPowerLoader.KerbMultiActive, BandPowerLoader.KerbMultiIdle));
            }
        }
    }

    // -------------------------------------------------------------------------
    // Parche 2: IdlePowerDraw  (potencia en standby)
    //
    // Fórmula: resultado = original * IdlePowerMultiplier[banda] / KerbMultiIdle
    //
    // Sin Kerbalism: EC idle = resultado = original * idleMult  ✓
    // Con Kerbalism: este valor es IGNORADO. Idle con Kerbalism se calcula
    //   como PowerDrawLinear * KerbMultiIdle * 1e-6, que ya está controlado
    //   por PowerMultiplier (parche 1). IdlePowerMultiplier no tiene efecto
    //   separado con Kerbalism instalado.
    // -------------------------------------------------------------------------
    // -------------------------------------------------------------------------
    // Parche 3: ModuleRealAntenna.PowerDrawLinear  (pantalla PAW)
    //
    // ModuleRealAntenna tiene su propia propiedad PowerDrawLinear independiente
    // de RealAntenna.PowerDrawLinear. RecalculateFields() la usa para pintar
    // "Power (Active)" en el PAW:
    //   sActivePowerConsumed = idleDraw + PowerDrawLinear / 1000  [en Watts]
    //
    // No aplicamos / KerbMultiActive aquí: el PAW muestra watts reales,
    // no pasa por la corrección de Kerbalism.
    // -------------------------------------------------------------------------
    [HarmonyPatch]
    static class PatchModulePowerDrawLinear
    {
        static MethodBase TargetMethod()
        {
            Type t = AccessTools.TypeByName("ModuleRealAntenna");
            if (t == null) t = AccessTools.TypeByName("RealAntennas.ModuleRealAntenna");
            if (t == null)
            {
                Debug.LogWarning("[GonsyPatch BandPower] ModuleRealAntenna no encontrado. Pantalla PAW no parcheada.");
                return null;
            }
            MethodBase method = AccessTools.PropertyGetter(t, "PowerDrawLinear");
            if (method == null)
                Debug.LogWarning("[GonsyPatch BandPower] PowerDrawLinear no encontrado en ModuleRealAntenna.");
            else
                Debug.Log("[GonsyPatch BandPower] Preparando parche PAW en " + t.FullName + ".PowerDrawLinear");
            return method;
        }

        static void Postfix(object __instance, ref float __result)
        {
            string band = BandHelper.GetBandNameFromModule(__instance);
            float m;
            if (band != null && BandPowerLoader.ActiveMult.TryGetValue(band, out m))
                __result = __result * m;
        }
    }

    [HarmonyPatch]
    static class PatchIdlePowerDraw
    {
        static MethodBase TargetMethod()
        {
            Type t = AccessTools.TypeByName("RealAntenna");
            if (t == null) t = AccessTools.TypeByName("RealAntennas.RealAntenna");
            if (t == null) t = AccessTools.TypeByName("Antenna.RealAntenna");
            if (t == null)
            {
                Debug.LogError("[GonsyPatch BandPower] Tipo RealAntenna no encontrado. IdlePowerDraw no parcheado.");
                return null;
            }
            MethodBase method = AccessTools.PropertyGetter(t, "IdlePowerDraw");
            if (method == null)
                Debug.LogError("[GonsyPatch BandPower] Propiedad IdlePowerDraw no encontrada en " + t.FullName);
            else
                Debug.Log("[GonsyPatch BandPower] Preparando parche en " + t.FullName + ".IdlePowerDraw");
            return method;
        }

        static void Postfix(object __instance, ref float __result)
        {
            string band = BandHelper.GetBandName(__instance);
            float m;
            if (band != null && BandPowerLoader.IdleMult.TryGetValue(band, out m))
            {
                __result = __result * m / BandPowerLoader.KerbMultiIdle;
            }
        }
    }
}
