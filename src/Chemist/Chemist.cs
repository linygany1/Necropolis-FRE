using Necro;
using Necro.Procedural;
using UnityEngine;

namespace NecroChemist
{
    // Торговец Химик в серебряном сундуке. Готовый он в игре есть, но без метки, поэтому игра его никогда не выбирала.
    // Из двух помеченных она сама выбирает поровну, и у всех игроков в одной игре одинаково.
    public static class Chemist
    {
        const string Silver = "ab-chemist-shop", Wooden = "ab-chemist-shop_wooden";

        public static void Apply()
        {
            AssetManifest.Entry silver = null, wooden = null;
            foreach (AssetManifest.Entry e in AssetManifest.Instance.Entries)
            {
                if (e.aref == null) continue;
                if (e.aref.EndsWith("/" + Silver)) silver = e;
                if (e.aref.EndsWith("/" + Wooden)) wooden = e;
            }
            if (silver == null || wooden == null) { Debug.LogError("[NecroChemist] chemist not found"); return; }
            silver.tags = wooden.tags;
            SeededPrefabContentProxy.ClearCachedLists();
            Debug.Log("[NecroChemist] silver chemist added");
        }
    }
}
