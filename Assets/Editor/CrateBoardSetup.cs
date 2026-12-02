using System;
using System.IO;
using ExamCards.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.Tilemaps;

namespace ExamCards.Editor
{
    /// <summary>
    /// The scene side of the board, part of <see cref="PickOneSceneSetup"/>: the tile assets made from the board's
    /// sprites, the <c>CrateBoard</c> object with its grid and tilemaps, and the camera behind the screen.
    /// </summary>
    static class CrateBoardSetup
    {
        const string TileFolder = "Assets/UI/Board/Tiles";
        const string ObjectName = "CrateBoard";
        const string MaterialPath =
            "Packages/com.unity.render-pipelines.universal/Runtime/Materials/Sprite-Unlit-Default.mat";

        /// <summary>The page colour, which shows around the board.</summary>
        static readonly Color32 Page = new(0xff, 0xf8, 0xf6, 0xff);

        static readonly Color32 FloorLight = new(0xff, 0xf1, 0xec, 0xff);
        static readonly Color32 FloorDark = new(0xff, 0xe9, 0xe2, 0xff);
        static readonly Color32 Line = new(0xf0, 0xd8, 0xd3, 0xff);

        /// <summary>Creates or updates the board in the open scene and returns it.</summary>
        public static CrateBoard Setup()
        {
            if (!AssetDatabase.IsValidFolder(TileFolder))
                AssetDatabase.CreateFolder("Assets/UI/Board", "Tiles");
            var white = LoadSprite("white");
            var floorLight = GetOrCreateTile("floor-light", white, FloorLight);
            var floorDark = GetOrCreateTile("floor-dark", white, FloorDark);
            var crate = GetOrCreateTile("crate", LoadSprite("crate-crate"), Color.white);
            var sealedCrate = GetOrCreateTile("sealed", LoadSprite("crate-sealed"), Color.white);
            var target = GetOrCreateTile("target", LoadSprite("crate-target"), Color.white);
            var bonus = GetOrCreateTile("bonus", LoadSprite("crate-bonus"), Color.white);
            AssetDatabase.SaveAssets();

            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (material == null)
                throw new InvalidOperationException($"Missing material {MaterialPath}.");

            var camera = Camera.main;
            if (camera == null)
                throw new InvalidOperationException("The scene has no main camera.");
            camera.orthographic = true;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Page;
            // HDR would shift the pastel tiles against the UI drawn over them.
            camera.allowHDR = false;
            camera.GetUniversalAdditionalCameraData().renderPostProcessing = false;
            EditorUtility.SetDirty(camera);

            var root = GameObject.Find(ObjectName);
            if (root == null)
                root = new GameObject(ObjectName);
            var board = Get<CrateBoard>(root);

            var backing = Get<SpriteRenderer>(Child(root, "Backing"));
            backing.sprite = white;
            backing.color = Line;
            backing.sharedMaterial = material;
            backing.sortingOrder = 0;
            backing.enabled = false;

            var gridObject = Child(root, "Grid");
            var grid = Get<Grid>(gridObject);
            var floor = Layer(gridObject, "Floor", material, 1);
            var crates = Layer(gridObject, "Crates", material, 2);

            var serialized = new SerializedObject(board);
            Assign(serialized, "_camera", camera);
            Assign(serialized, "_grid", grid);
            Assign(serialized, "_backing", backing);
            Assign(serialized, "_floor", floor);
            Assign(serialized, "_crates", crates);
            Assign(serialized, "_floorLight", floorLight);
            Assign(serialized, "_floorDark", floorDark);
            Assign(serialized, "_crateTile", crate);
            Assign(serialized, "_sealedTile", sealedCrate);
            Assign(serialized, "_targetTile", target);
            Assign(serialized, "_bonusTile", bonus);
            serialized.ApplyModifiedPropertiesWithoutUndo();
            return board;
        }

        static void Assign(SerializedObject serialized, string property, UnityEngine.Object value) =>
            serialized.FindProperty(property).objectReferenceValue = value;

        static Sprite LoadSprite(string name)
        {
            var path = BoardSpriteImport.Folder + name + ".png";
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            return sprite != null ? sprite : throw new FileNotFoundException($"Missing sprite {path}.");
        }

        static Tile GetOrCreateTile(string name, Sprite sprite, Color color)
        {
            var path = $"{TileFolder}/{name}.asset";
            var tile = AssetDatabase.LoadAssetAtPath<Tile>(path);
            var isNew = tile == null;
            if (isNew)
                tile = ScriptableObject.CreateInstance<Tile>();
            tile.sprite = sprite;
            tile.color = color;
            tile.colliderType = Tile.ColliderType.None;
            if (isNew)
                AssetDatabase.CreateAsset(tile, path);
            else
                EditorUtility.SetDirty(tile);
            return tile;
        }

        static GameObject Child(GameObject parent, string name)
        {
            var child = parent.transform.Find(name);
            if (child != null)
                return child.gameObject;
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            return go;
        }

        static T Get<T>(GameObject go) where T : Component =>
            go.TryGetComponent(out T component) ? component : go.AddComponent<T>();

        static Tilemap Layer(GameObject grid, string name, Material material, int order)
        {
            var go = Child(grid, name);
            var tilemap = Get<Tilemap>(go);
            var renderer = Get<TilemapRenderer>(go);
            renderer.sharedMaterial = material;
            renderer.sortingOrder = order;
            // Empty and hidden until the screen lays a board.
            tilemap.ClearAllTiles();
            renderer.enabled = false;
            return tilemap;
        }
    }
}
