using UnityEngine;

namespace DeForest.Factory
{
    /// <summary>
    /// First-person Bauhammer (build hammer) silhouette, matching primitive axe viewmodel style.
    /// </summary>
    public static class FactoryBauhammerVisual
    {
        private static Material _handleMat;
        private static Material _headMat;

        public static GameObject Build()
        {
            EnsureMats();
            GameObject root = new GameObject("VM_Bauhammer");

            // Wood handle (axe-like proportions).
            CreatePrim(PrimitiveType.Cube, "Handle", root.transform,
                new Vector3(0f, 0.02f, 0f), new Vector3(0.05f, 0.55f, 0.05f), _handleMat);

            // Hammer head — block + slight claw poll.
            CreatePrim(PrimitiveType.Cube, "Head", root.transform,
                new Vector3(0.08f, 0.28f, 0f), new Vector3(0.20f, 0.12f, 0.08f), _headMat);
            CreatePrim(PrimitiveType.Cube, "Claw", root.transform,
                new Vector3(-0.06f, 0.28f, 0f), new Vector3(0.10f, 0.06f, 0.04f), _headMat);
            CreatePrim(PrimitiveType.Cube, "Face", root.transform,
                new Vector3(0.17f, 0.28f, 0f), new Vector3(0.04f, 0.10f, 0.10f), _headMat);

            // No colliders on viewmodels.
            Collider[] cols = root.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] != null)
                {
                    Object.Destroy(cols[i]);
                }
            }

            return root;
        }

        private static void EnsureMats()
        {
            if (_handleMat == null)
            {
                _handleMat = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
                _handleMat.color = new Color(0.45f, 0.28f, 0.14f, 1f);
            }

            if (_headMat == null)
            {
                _headMat = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
                _headMat.color = new Color(0.55f, 0.58f, 0.62f, 1f);
            }
        }

        private static void CreatePrim(
            PrimitiveType type,
            string name,
            Transform parent,
            Vector3 localPos,
            Vector3 localScale,
            Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = localScale;
            Renderer r = go.GetComponent<Renderer>();
            if (r != null && mat != null)
            {
                r.sharedMaterial = mat;
            }
        }
    }
}
