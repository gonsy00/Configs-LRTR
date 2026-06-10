// GonsyIVAScalePatch.cs
//
// PROBLEMA (confirmado con diagnostico GonsyIVADiag):
//   InternalModel.transform.localScale siempre es (1,1,1) aunque el part
//   tenga rescaleFactor=1.6 (LRTR). KSP lee scaleAll del config pero lo
//   procesa y elimina antes de que llegue a InternalModel.Load().
//   InternalModel.OnUpdate() resetea el transform cada frame, por lo que
//   cualquier escala aplicada en Load() no persiste.
//
// SOLUCION (matematica directa):
//   Postfix en InternalModel.OnUpdate() que lee part.rescaleFactor y lo
//   aplica como localScale al transform del InternalModel cada frame.
//   No depende de scaleAll ni de ningun valor de config — usa el
//   rescaleFactor real que ya tiene el part en memoria.
//
//   InternalModel.part esta confirmado como campo publico del tipo.
//   part.rescaleFactor es el valor final despues de todos los parches MM
//   (1.6 para la mayoria de parts con LRTR).
//
// COMPILACION: .\compile_ivascale.ps1
// SALIDA: GameData/GonsyPatch/IVAPatch/Plugins/GonsyIVAScale.dll

using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace GonsyPatch
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class IVAScalePatchLoader : MonoBehaviour
    {
        void Awake()
        {
            DontDestroyOnLoad(gameObject);

            var harmony = new Harmony("com.gonsypatch.ivascale");

            MethodInfo onUpdate = AccessTools.Method(typeof(InternalModel), "OnUpdate");
            if (onUpdate != null)
            {
                harmony.Patch(onUpdate,
                    postfix: new HarmonyMethod(typeof(InternalModelPatch), "OnUpdate_Postfix"));
                Debug.Log("[GonsyPatch IVAScale] Listo: InternalModel.OnUpdate parcheado.");
            }
            else
            {
                Debug.LogWarning("[GonsyPatch IVAScale] InternalModel.OnUpdate no encontrado.");
            }
        }
    }

    static class InternalModelPatch
    {
        static bool _logged = false;

        public static void OnUpdate_Postfix(InternalModel __instance)
        {
            try
            {
                Part p = __instance.part;
                if (p == null) return;

                float r = p.rescaleFactor;

                // Solo actuar si hay rescale significativo
                if (Mathf.Approximately(r, 1f)) return;

                Vector3 target = new Vector3(r, r, r);

                if (__instance.transform.localScale == target) return;

                __instance.transform.localScale = target;

                if (!_logged)
                {
                    _logged = true;
                    Debug.Log("[GonsyPatch IVAScale] Aplicado: \"" + __instance.internalName +
                              "\" rescaleFactor=" + r +
                              " -> transform.localScale=" + target);
                }
            }
            catch (Exception e)
            {
                Debug.LogError("[GonsyPatch IVAScale] Error: " + e);
            }
        }
    }
}
