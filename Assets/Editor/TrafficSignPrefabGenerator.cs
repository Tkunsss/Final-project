using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class TrafficSignPrefabGenerator
{
    private const int ExpectedSignCount = 30;
    private const string ManifestPath =
        "Assets/TrafficSigns/Textures/Cambodian_Traffic_Signs_30/manifest.csv";
    private const string TextureDirectory =
        "Assets/TrafficSigns/Textures/Cambodian_Traffic_Signs_30";
    private const string PrefabDirectory = "Assets/TrafficSigns/Prefabs";
    private const string MaterialDirectory = "Assets/TrafficSigns/Materials";
    private const string RuntimeScriptDirectory = "Assets/Scripts/TrafficSigns";

    [MenuItem("Tools/Traffic Signs/Generate 30 Sign Prefabs")]
    private static void GenerateFromMenu()
    {
        GenerateFromManifest();
    }

    public static void GenerateFromManifest()
    {
        List<SignRecord> signs = ReadManifest();
        if (signs.Count != ExpectedSignCount)
        {
            throw new InvalidDataException(
                "Expected " + ExpectedSignCount + " manifest records, found " + signs.Count + ".");
        }

        Shader litShader = FindShader("Universal Render Pipeline/Lit");
        Shader unlitShader = FindShader("Universal Render Pipeline/Unlit");
        ValidateInputsAndOutputs(signs);
        EnsureFolderExists(PrefabDirectory);
        EnsureFolderExists(MaterialDirectory);
        EnsureFolderExists(RuntimeScriptDirectory);

        Material postMaterial = CreateMaterial(
            "TrafficSign_Post_Metal",
            MaterialDirectory + "/TrafficSign_Post_Metal.mat",
            litShader,
            new Color(0.42f, 0.45f, 0.48f),
            0.72f,
            0.5f);
        Material boardMaterial = CreateMaterial(
            "TrafficSign_Board_Back",
            MaterialDirectory + "/TrafficSign_Board_Back.mat",
            litShader,
            new Color(0.16f, 0.18f, 0.2f),
            0.15f,
            0.35f);

        for (int i = 0; i < signs.Count; i++)
        {
            SignRecord sign = signs[i];
            sign.FaceMaterial = CreateFaceMaterial(sign, unlitShader);
            CreatePrefab(sign, postMaterial, boardMaterial);
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        ValidateGeneratedAssets(signs);
        Debug.Log("Generated and validated " + signs.Count + " Cambodian traffic sign prefabs.");
    }

    private static List<SignRecord> ReadManifest()
    {
        if (!File.Exists(ManifestPath))
            throw new FileNotFoundException("Traffic sign manifest was not found.", ManifestPath);

        List<string[]> rows = ParseCsv(File.ReadAllText(ManifestPath));
        if (rows.Count < 2)
            throw new InvalidDataException("Traffic sign manifest has no data rows.");

        string[] headers = rows[0];
        headers[0] = headers[0].TrimStart('\uFEFF');
        int codeColumn = FindColumn(headers, "Code");
        int categoryColumn = FindColumn(headers, "Category");
        int nameColumn = FindColumn(headers, "English meaning (PDF wording)");
        int textureColumn = FindColumn(headers, "Texture file");

        List<SignRecord> signs = new List<SignRecord>();
        for (int rowIndex = 1; rowIndex < rows.Count; rowIndex++)
        {
            string[] row = rows[rowIndex];
            if (row.Length == 1 && string.IsNullOrWhiteSpace(row[0]))
                continue;
            if (row.Length != headers.Length)
            {
                throw new InvalidDataException(
                    "Manifest row " + (rowIndex + 1) + " has " + row.Length
                    + " fields; expected " + headers.Length + ".");
            }

            signs.Add(new SignRecord
            {
                Code = row[codeColumn].Trim(),
                Category = row[categoryColumn].Trim(),
                Name = row[nameColumn].Trim(),
                TextureFile = row[textureColumn].Trim()
            });
        }

        return signs;
    }

    private static List<string[]> ParseCsv(string csv)
    {
        List<string[]> rows = new List<string[]>();
        using (StringReader reader = new StringReader(csv))
        {
            string line;
            int lineNumber = 0;
            while ((line = reader.ReadLine()) != null)
            {
                lineNumber++;
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                List<string> fields = new List<string>();
                StringBuilder field = new StringBuilder();
                bool insideQuotes = false;
                for (int i = 0; i < line.Length; i++)
                {
                    char character = line[i];
                    if (character == '"')
                    {
                        if (insideQuotes && i + 1 < line.Length && line[i + 1] == '"')
                        {
                            field.Append('"');
                            i++;
                        }
                        else
                        {
                            insideQuotes = !insideQuotes;
                        }
                    }
                    else if (character == ',' && !insideQuotes)
                    {
                        fields.Add(field.ToString());
                        field.Length = 0;
                    }
                    else
                    {
                        field.Append(character);
                    }
                }

                if (insideQuotes)
                    throw new InvalidDataException("Unclosed quoted field on manifest line " + lineNumber + ".");

                fields.Add(field.ToString());
                rows.Add(fields.ToArray());
            }
        }

        return rows;
    }

    private static int FindColumn(string[] headers, string columnName)
    {
        for (int i = 0; i < headers.Length; i++)
        {
            if (string.Equals(headers[i].Trim(), columnName, StringComparison.Ordinal))
                return i;
        }

        throw new InvalidDataException("Manifest is missing the '" + columnName + "' column.");
    }

    private static void ValidateInputsAndOutputs(List<SignRecord> signs)
    {
        HashSet<string> codes = new HashSet<string>(StringComparer.Ordinal);
        HashSet<string> textureFiles = new HashSet<string>(StringComparer.Ordinal);
        List<string> prefabCollisions = new List<string>();

        if (Directory.Exists(PrefabDirectory))
        {
            string[] existingPrefabs = Directory.GetFiles(
                PrefabDirectory,
                "*.prefab",
                SearchOption.AllDirectories);
            if (existingPrefabs.Length > 0)
            {
                throw new IOException(
                    "Prefab output folder already contains prefab assets. "
                    + "No existing prefabs were overwritten.");
            }
        }

        for (int i = 0; i < signs.Count; i++)
        {
            SignRecord sign = signs[i];
            if (string.IsNullOrWhiteSpace(sign.Code)
                || string.IsNullOrWhiteSpace(sign.Category)
                || string.IsNullOrWhiteSpace(sign.Name))
            {
                throw new InvalidDataException("Manifest row " + (i + 2) + " has an empty required field.");
            }
            if (!codes.Add(sign.Code))
                throw new InvalidDataException("Duplicate sign code in manifest: " + sign.Code);
            if (!textureFiles.Add(sign.TextureFile))
                throw new InvalidDataException("Duplicate texture filename in manifest: " + sign.TextureFile);
            if (!string.Equals(sign.TextureFile, sign.Code + ".png", StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    "Texture filename does not match sign code for " + sign.Code + ": " + sign.TextureFile);
            }

            string texturePath = TextureDirectory + "/" + sign.TextureFile;
            if (!File.Exists(texturePath))
                throw new FileNotFoundException("Texture listed in the manifest is missing.", texturePath);

            sign.Texture = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
            if (sign.Texture == null)
                throw new InvalidDataException("Unity could not load texture " + texturePath + ".");
            if (sign.Texture.width != sign.Texture.height)
            {
                throw new InvalidDataException(
                    "Texture must be square to preserve the artwork aspect ratio: " + texturePath);
            }

            string prefabPath = PrefabDirectory + "/" + sign.Code + ".prefab";
            string faceMaterialPath = MaterialDirectory + "/" + sign.Code + "_Face.mat";
            if (AssetExists(prefabPath))
                prefabCollisions.Add(prefabPath);
            if (AssetExists(faceMaterialPath))
                prefabCollisions.Add(faceMaterialPath);
        }

        if (AssetExists(MaterialDirectory + "/TrafficSign_Post_Metal.mat"))
            prefabCollisions.Add(MaterialDirectory + "/TrafficSign_Post_Metal.mat");
        if (AssetExists(MaterialDirectory + "/TrafficSign_Board_Back.mat"))
            prefabCollisions.Add(MaterialDirectory + "/TrafficSign_Board_Back.mat");

        if (prefabCollisions.Count > 0)
        {
            throw new IOException(
                "Generation would overwrite existing assets: " + string.Join(", ", prefabCollisions.ToArray()));
        }
    }

    private static bool AssetExists(string assetPath)
    {
        return File.Exists(assetPath) || AssetDatabase.LoadMainAssetAtPath(assetPath) != null;
    }

    private static Shader FindShader(string shaderName)
    {
        Shader shader = Shader.Find(shaderName);
        if (shader == null)
            throw new InvalidOperationException("Required URP shader was not found: " + shaderName);
        return shader;
    }

    private static void EnsureFolderExists(string folderPath)
    {
        if (AssetDatabase.IsValidFolder(folderPath))
            return;

        int separator = folderPath.LastIndexOf('/');
        if (separator <= 0)
            throw new InvalidOperationException("Cannot create asset folder: " + folderPath);

        string parent = folderPath.Substring(0, separator);
        string name = folderPath.Substring(separator + 1);
        EnsureFolderExists(parent);

        string guid = AssetDatabase.CreateFolder(parent, name);
        if (string.IsNullOrEmpty(guid))
            throw new IOException("Unity could not create asset folder: " + folderPath);
    }

    private static Material CreateMaterial(
        string materialName,
        string assetPath,
        Shader shader,
        Color color,
        float metallic,
        float smoothness)
    {
        Material material = new Material(shader);
        material.name = materialName;
        SetBaseColor(material, color);
        if (material.HasProperty("_Metallic"))
            material.SetFloat("_Metallic", metallic);
        if (material.HasProperty("_Smoothness"))
            material.SetFloat("_Smoothness", smoothness);
        AssetDatabase.CreateAsset(material, assetPath);
        return material;
    }

    private static Material CreateFaceMaterial(SignRecord sign, Shader shader)
    {
        string assetPath = MaterialDirectory + "/" + sign.Code + "_Face.mat";
        Material material = new Material(shader);
        material.name = sign.Code + "_Face";
        SetBaseColor(material, Color.white);
        if (!material.HasProperty("_BaseMap"))
        {
            UnityEngine.Object.DestroyImmediate(material);
            throw new InvalidOperationException("URP Unlit shader has no _BaseMap property.");
        }

        material.SetTexture("_BaseMap", sign.Texture);
        AssetDatabase.CreateAsset(material, assetPath);
        return material;
    }

    private static void SetBaseColor(Material material, Color color)
    {
        if (material.HasProperty("_BaseColor"))
            material.SetColor("_BaseColor", color);
        else if (material.HasProperty("_Color"))
            material.SetColor("_Color", color);
    }

    private static void CreatePrefab(SignRecord sign, Material postMaterial, Material boardMaterial)
    {
        GameObject root = new GameObject(sign.Code);
        try
        {
            root.AddComponent<TrafficSignData>().Configure(
                sign.Code,
                sign.Name,
                sign.Category,
                sign.Texture);

            CreatePart(
                PrimitiveType.Cylinder,
                "MetalPost",
                root.transform,
                new Vector3(0f, 1.35f, -0.08f),
                new Vector3(0.08f, 1.35f, 0.08f),
                postMaterial);
            CreatePart(
                PrimitiveType.Cube,
                "BackingBoard",
                root.transform,
                new Vector3(0f, 2.35f, 0f),
                new Vector3(1.08f, 1.08f, 0.06f),
                boardMaterial);
            CreatePart(
                PrimitiveType.Quad,
                "SignFace",
                root.transform,
                new Vector3(0f, 2.35f, 0.031f),
                Vector3.one,
                sign.FaceMaterial);

            string prefabPath = PrefabDirectory + "/" + sign.Code + ".prefab";
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            if (prefab == null)
                throw new IOException("Unity failed to save prefab " + prefabPath + ".");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    private static void CreatePart(
        PrimitiveType primitiveType,
        string partName,
        Transform parent,
        Vector3 localPosition,
        Vector3 localScale,
        Material material)
    {
        GameObject part = GameObject.CreatePrimitive(primitiveType);
        part.name = partName;
        part.transform.SetParent(parent, false);
        part.transform.localPosition = localPosition;
        part.transform.localRotation = Quaternion.identity;
        part.transform.localScale = localScale;

        Collider collider = part.GetComponent<Collider>();
        if (collider != null)
            UnityEngine.Object.DestroyImmediate(collider);

        MeshRenderer renderer = part.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
    }

    private static void ValidateGeneratedAssets(List<SignRecord> signs)
    {
        string[] prefabFiles = Directory.GetFiles(
            PrefabDirectory,
            "*.prefab",
            SearchOption.TopDirectoryOnly);
        if (prefabFiles.Length != ExpectedSignCount)
        {
            throw new InvalidDataException(
                "Expected exactly " + ExpectedSignCount + " prefabs, found " + prefabFiles.Length + ".");
        }

        for (int i = 0; i < signs.Count; i++)
        {
            SignRecord sign = signs[i];
            string prefabPath = PrefabDirectory + "/" + sign.Code + ".prefab";
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
                throw new InvalidDataException("Generated prefab is missing: " + prefabPath);

            TrafficSignData data = prefab.GetComponent<TrafficSignData>();
            if (data == null
                || data.SignCode != sign.Code
                || data.SignName != sign.Name
                || data.Category != sign.Category
                || data.AssociatedTexture != sign.Texture)
            {
                throw new InvalidDataException("Prefab metadata does not match the manifest: " + prefabPath);
            }

            Transform face = prefab.transform.Find("SignFace");
            MeshRenderer renderer = face == null ? null : face.GetComponent<MeshRenderer>();
            if (renderer == null
                || renderer.sharedMaterial == null
                || renderer.sharedMaterial.mainTexture != sign.Texture)
            {
                throw new InvalidDataException("Prefab face texture does not match the manifest: " + prefabPath);
            }
        }
    }

    private sealed class SignRecord
    {
        public string Code;
        public string Name;
        public string Category;
        public string TextureFile;
        public Texture2D Texture;
        public Material FaceMaterial;
    }
}
