#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;
using DeForest.Factory;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Creates default Industry ScriptableObject assets under Assets/_Project/Data/Factory.
    /// Menu: Tools → Deforest → Build Factory Data.
    /// </summary>
    public static class FactoryDataBuilder
    {
        private const string DataRoot = "Assets/_Project/Data/Factory";

        [MenuItem("Tools/Deforest/Build Factory Data")]
        public static void BuildFactoryData()
        {
            EnsureFolder("Assets/_Project");
            EnsureFolder("Assets/_Project/Data");
            EnsureFolder(DataRoot);
            EnsureFolder($"{DataRoot}/Recipes");

            MachineRecipeSO[] recipes = new MachineRecipeSO[IndustryCatalog.RecipeSeeds.Length];
            for (int i = 0; i < IndustryCatalog.RecipeSeeds.Length; i++)
            {
                IndustryCatalog.RecipeSeed seed = IndustryCatalog.RecipeSeeds[i];
                string path = $"{DataRoot}/Recipes/Recipe_{seed.id}.asset";
                MachineRecipeSO recipe = LoadOrCreate<MachineRecipeSO>(path);
                recipe.ApplySeed(
                    seed.id,
                    seed.displayName,
                    seed.description,
                    seed.input,
                    seed.inputAmount,
                    seed.output,
                    seed.outputAmount,
                    seed.processSeconds,
                    seed.salePerOutput,
                    seed.machineId);
                EditorUtility.SetDirty(recipe);
                recipes[i] = recipe;
            }

            IndustryConfigSO config = LoadOrCreate<IndustryConfigSO>($"{DataRoot}/IndustryConfig.asset");
            config.SetUnlockRequiredLogs(IndustryConfigSO.DefaultUnlockRequiredLogs);
            config.SetRecipes(recipes);
            config.SetMachines(IndustryCatalog.BuildMachineEntries());
            config.SetBelts(IndustryCatalog.BuildBeltEntries());
            config.SetItemSaleValues(IndustryCatalog.BuildSaleEntries());
            EditorUtility.SetDirty(config);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[FactoryDataBuilder] Wrote {recipes.Length} recipes + IndustryConfig under {DataRoot}");
        }

        private static T LoadOrCreate<T>(string path) where T : ScriptableObject
        {
            T asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset != null)
            {
                return asset;
            }

            asset = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(asset, path);
            return asset;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
            {
                return;
            }

            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            string name = Path.GetFileName(path);
            if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent))
            {
                EnsureFolder(parent);
            }

            if (!string.IsNullOrEmpty(parent) && !string.IsNullOrEmpty(name))
            {
                AssetDatabase.CreateFolder(parent, name);
            }
        }
    }
}
#endif
