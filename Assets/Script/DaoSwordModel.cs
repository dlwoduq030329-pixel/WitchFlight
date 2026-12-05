using UnityEngine;

// Procedural wuxia dao (single-edged broad saber) for the blade focus perk. Tip points along +Z, edge faces -Y.
public static class DaoSwordModel
{
    private const float BladeLength = 1.55f;
    private static Mesh bladeMesh;
    private static Material steel, edge, gold, wrap, tassel;

    public static GameObject Create(Transform parent)
    {
        EnsureAssets();
        var root = new GameObject("Dao sword");
        root.transform.SetParent(parent, false);
        var blade = new GameObject("Blade");
        blade.transform.SetParent(root.transform, false);
        blade.AddComponent<MeshFilter>().sharedMesh = bladeMesh;
        blade.AddComponent<MeshRenderer>().sharedMaterials = new[] { steel, edge };
        Part(root, PrimitiveType.Cylinder, "Guard", new Vector3(0f, -.06f, 0f), new Vector3(.24f, .016f, .24f), gold, 90f);
        Part(root, PrimitiveType.Cylinder, "Grip", new Vector3(0f, -.03f, -.21f), new Vector3(.055f, .19f, .055f), wrap, 90f);
        Part(root, PrimitiveType.Cylinder, "Grip ring", new Vector3(0f, -.03f, -.07f), new Vector3(.065f, .012f, .065f), gold, 90f);
        Part(root, PrimitiveType.Cylinder, "Grip ring", new Vector3(0f, -.03f, -.33f), new Vector3(.065f, .012f, .065f), gold, 90f);
        Part(root, PrimitiveType.Sphere, "Pommel", new Vector3(0f, -.03f, -.42f), new Vector3(.075f, .075f, .075f), gold, 0f);
        Part(root, PrimitiveType.Cube, "Tassel", new Vector3(-.012f, -.15f, -.44f), new Vector3(.022f, .24f, .022f), tassel, 0f, 8f);
        Part(root, PrimitiveType.Cube, "Tassel", new Vector3(.012f, -.15f, -.45f), new Vector3(.022f, .22f, .022f), tassel, 0f, -8f);
        return root;
    }

    private static void Part(GameObject root, PrimitiveType type, string name, Vector3 position, Vector3 scale, Material material, float pitch, float roll = 0f)
    {
        var part = GameObject.CreatePrimitive(type);
        part.name = name;
        var collider = part.GetComponent<Collider>();
        if (collider != null)
        {
            if (Application.isPlaying) Object.Destroy(collider);
            else Object.DestroyImmediate(collider);
        }
        part.transform.SetParent(root.transform, false);
        part.transform.localPosition = position;
        part.transform.localRotation = Quaternion.Euler(pitch, 0f, roll);
        part.transform.localScale = scale;
        part.GetComponent<Renderer>().sharedMaterial = material;
    }

    private static void EnsureAssets()
    {
        if (bladeMesh == null) bladeMesh = BuildBlade();
        if (steel == null) steel = Lit(new Color(.78f, .82f, .9f), .95f, .88f, new Color(.08f, .1f, .14f));
        if (edge == null) edge = Lit(Color.white, .6f, .95f, new Color(.7f, .95f, 1.2f));
        if (gold == null) gold = Lit(new Color(.9f, .68f, .25f), 1f, .7f, new Color(.08f, .05f, 0f));
        if (wrap == null) wrap = Lit(new Color(.3f, .06f, .05f), 0f, .35f, Color.black);
        if (tassel == null) tassel = Lit(new Color(.85f, .08f, .08f), 0f, .3f, new Color(.18f, 0f, 0f));
    }

    private static Material Lit(Color color, float metallic, float smoothness, Color emission)
    {
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) return CombatPresentation.CreateEffectMaterial(color);
        var material = new Material(shader);
        material.SetColor("_BaseColor", color);
        material.SetFloat("_Metallic", metallic);
        material.SetFloat("_Smoothness", smoothness);
        material.SetFloat("_Cull", 0f);
        if (emission.maxColorComponent > 0f)
        {
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", emission);
        }
        return material;
    }

    // Faceted blade: straight spine with a slight rise, edge widening toward a clipped, upswept point.
    private static Mesh BuildBlade()
    {
        const int stations = 18;
        var spine = new Vector3[stations + 1];
        var edgeLine = new Vector3[stations + 1];
        var bevel = new Vector3[stations + 1];
        var half = new float[stations + 1];
        for (int i = 0; i <= stations; i++)
        {
            float u = i / (float)stations, z = u * BladeLength;
            float spineY = .05f * u * u;
            float width = Mathf.Lerp(.1f, .21f, Mathf.Pow(u, 1.4f));
            const float tipStart = .84f;
            if (u > tipStart) width *= Mathf.Sqrt(Mathf.Max(0f, 1f - (u - tipStart) / (1f - tipStart)));
            spine[i] = new Vector3(0f, spineY, z);
            edgeLine[i] = new Vector3(0f, spineY - width, z);
            bevel[i] = Vector3.Lerp(spine[i], edgeLine[i], .72f);
            half[i] = Mathf.Lerp(.018f, .009f, u);
        }
        var vertices = new System.Collections.Generic.List<Vector3>();
        var body = new System.Collections.Generic.List<int>();
        var sharp = new System.Collections.Generic.List<int>();
        void Quad(System.Collections.Generic.List<int> tris, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int start = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
            tris.Add(start); tris.Add(start + 1); tris.Add(start + 2);
            tris.Add(start); tris.Add(start + 2); tris.Add(start + 3);
        }
        for (int i = 0; i < stations; i++)
        {
            int j = i + 1;
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 s0 = spine[i] + Vector3.right * half[i] * side, s1 = spine[j] + Vector3.right * half[j] * side;
                Vector3 b0 = bevel[i] + Vector3.right * half[i] * .6f * side, b1 = bevel[j] + Vector3.right * half[j] * .6f * side;
                Quad(body, s0, s1, b1, b0);
                Quad(sharp, b0, b1, edgeLine[j], edgeLine[i]);
            }
            Quad(body, spine[i] + Vector3.left * half[i], spine[j] + Vector3.left * half[j],
                spine[j] + Vector3.right * half[j], spine[i] + Vector3.right * half[i]);
        }
        var mesh = new Mesh { name = "Dao blade" };
        mesh.SetVertices(vertices);
        mesh.subMeshCount = 2;
        mesh.SetTriangles(body, 0);
        mesh.SetTriangles(sharp, 1);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }
}
