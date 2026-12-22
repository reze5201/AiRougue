using System.Collections.Generic;
using AiRougue.Runtime.Assets;
using NUnit.Framework;
using UnityEngine;

namespace AiRougue.Tests.EditMode
{
    [TestFixture]
    public class AssetCatalogTests
    {
        private AssetCatalog _catalog;
        private List<Object> _objectsToDestroy;

        [SetUp]
        public void SetUp()
        {
            _catalog = ScriptableObject.CreateInstance<AssetCatalog>();
            _objectsToDestroy = new List<Object>();
        }

        [TearDown]
        public void TearDown()
        {
            if (_catalog != null)
            {
                Object.DestroyImmediate(_catalog);
                _catalog = null;
            }

            if (_objectsToDestroy != null)
            {
                for (int i = _objectsToDestroy.Count - 1; i >= 0; i--)
                {
                    if (_objectsToDestroy[i] != null)
                    {
                        Object.DestroyImmediate(_objectsToDestroy[i]);
                    }
                }

                _objectsToDestroy.Clear();
            }

            PlaceholderVisualFactory.ClearCache();
        }

        [Test]
        public void GetVisualSprite_MissingVisualId_ReturnsCachedStandingPlaceholder()
        {
            Sprite first = _catalog.GetVisualSprite("enemy_slime");
            Assert.IsNotNull(first);
            Assert.IsNotNull(first.texture);
            Assert.AreEqual(32f, first.pixelsPerUnit, 0.0001f);
            Assert.AreEqual(0f, first.bounds.min.y, 0.0001f);

            Sprite second = _catalog.GetVisualSprite("enemy_slime");
            Assert.AreSame(first, second);
            Assert.AreSame(first.texture, second.texture);
        }

        [Test]
        public void GetVisualSprite_DifferentIds_HaveDistinctColors()
        {
            Sprite slime = _catalog.GetVisualSprite("enemy_slime");
            Sprite bat = _catalog.GetVisualSprite("enemy_bat");
            Assert.IsNotNull(slime);
            Assert.IsNotNull(bat);
            Assert.AreNotSame(slime, bat);

            Color slimeColor = slime.texture.GetPixel(slime.texture.width / 2, slime.texture.height / 2);
            Color batColor = bat.texture.GetPixel(bat.texture.width / 2, bat.texture.height / 2);
            Assert.AreNotEqual(slimeColor, batColor);

            Color borderColor = slime.texture.GetPixel(0, 0);
            Assert.AreNotEqual(slimeColor, borderColor);
        }

        [Test]
        public void GetIconSprite_MissingIconId_ReturnsCachedCenterPivotPlaceholder()
        {
            Sprite first = _catalog.GetIconSprite("icon_fireball");
            Assert.IsNotNull(first);
            Assert.AreEqual(-0.5f, first.bounds.min.y, 0.0001f);
            Assert.AreSame(first, _catalog.GetIconSprite("icon_fireball"));
        }

        [Test]
        public void GetSprites_MissingIdAndNoFallback_ReturnsNull()
        {
            Assert.IsNull(_catalog.GetVisualSprite("missing_visual", false));
            Assert.IsNull(_catalog.GetIconSprite("missing_icon", false));
        }

        [Test]
        public void ConfiguredVisualAndIconSprites_AreReturnedInsteadOfPlaceholder()
        {
            Sprite configuredVisual = CreateDummySprite("ConfiguredVisual");
            Sprite configuredIcon = CreateDummySprite("ConfiguredIcon");

            Assert.IsFalse(_catalog.HasVisualSprite("char_melee"));
            Assert.IsFalse(_catalog.HasIconSprite("icon_slash"));

            _catalog.SetVisualSprite("char_melee", configuredVisual);
            _catalog.SetIconSprite("icon_slash", configuredIcon);

            Assert.IsTrue(_catalog.HasVisualSprite("char_melee"));
            Assert.IsTrue(_catalog.HasIconSprite("icon_slash"));
            Assert.AreSame(configuredVisual, _catalog.GetVisualSprite("char_melee"));
            Assert.AreSame(configuredVisual, _catalog.GetVisualSprite("char_melee", false));
            Assert.AreSame(configuredIcon, _catalog.GetIconSprite("icon_slash"));
            Assert.AreSame(configuredIcon, _catalog.GetIconSprite("icon_slash", false));
        }

        [Test]
        public void TryGetPrefab_HitAndMiss_Works()
        {
            GameObject prefab = new GameObject("TestPrefab");
            _objectsToDestroy.Add(prefab);
            _catalog.SetPrefab("vfx_explosion", prefab);

            GameObject found;
            Assert.IsTrue(_catalog.TryGetPrefab("vfx_explosion", out found));
            Assert.AreSame(prefab, found);

            GameObject missing;
            Assert.IsFalse(_catalog.TryGetPrefab("vfx_not_found", out missing));
            Assert.IsNull(missing);

            _catalog.SetPrefab("vfx_explosion", null);
            Assert.IsFalse(_catalog.TryGetPrefab("vfx_explosion", out found));
            Assert.IsNull(found);
        }

        [Test]
        public void TryGetAudio_HitAndMiss_Works()
        {
            AudioClip clip = AudioClip.Create("TestClip", 128, 1, 44100, false);
            _objectsToDestroy.Add(clip);
            _catalog.SetAudio("sfx_hit", clip);

            AudioClip found;
            Assert.IsTrue(_catalog.TryGetAudio("sfx_hit", out found));
            Assert.AreSame(clip, found);

            AudioClip missing;
            Assert.IsFalse(_catalog.TryGetAudio("sfx_not_found", out missing));
            Assert.IsNull(missing);

            _catalog.SetAudio("sfx_hit", null);
            Assert.IsFalse(_catalog.TryGetAudio("sfx_hit", out found));
            Assert.IsNull(found);
        }

        [Test]
        public void BlankOrNullIds_AreHandledSafely()
        {
            string[] blankIds = new string[] { null, "", "   " };
            Sprite dummy = CreateDummySprite("Dummy");
            GameObject prefab = new GameObject("BlankIdPrefab");
            _objectsToDestroy.Add(prefab);
            AudioClip clip = AudioClip.Create("BlankIdClip", 128, 1, 44100, false);
            _objectsToDestroy.Add(clip);

            for (int i = 0; i < blankIds.Length; i++)
            {
                string id = blankIds[i];
                Assert.IsNotNull(_catalog.GetVisualSprite(id));
                Assert.IsNotNull(_catalog.GetIconSprite(id));
                Assert.IsNull(_catalog.GetVisualSprite(id, false));
                Assert.IsNull(_catalog.GetIconSprite(id, false));
                Assert.IsFalse(_catalog.HasVisualSprite(id));
                Assert.IsFalse(_catalog.HasIconSprite(id));

                GameObject foundPrefab;
                Assert.IsFalse(_catalog.TryGetPrefab(id, out foundPrefab));
                Assert.IsNull(foundPrefab);

                AudioClip foundClip;
                Assert.IsFalse(_catalog.TryGetAudio(id, out foundClip));
                Assert.IsNull(foundClip);

                Assert.DoesNotThrow(delegate { _catalog.SetVisualSprite(id, dummy); });
                Assert.DoesNotThrow(delegate { _catalog.SetIconSprite(id, dummy); });
                Assert.DoesNotThrow(delegate { _catalog.SetPrefab(id, prefab); });
                Assert.DoesNotThrow(delegate { _catalog.SetAudio(id, clip); });
                Assert.IsFalse(_catalog.HasVisualSprite(id));
                Assert.IsFalse(_catalog.HasIconSprite(id));
            }
        }

        private Sprite CreateDummySprite(string name)
        {
            Texture2D texture = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            texture.name = name + "_Texture";
            _objectsToDestroy.Add(texture);

            Sprite sprite = Sprite.Create(texture, new Rect(0f, 0f, 4f, 4f), new Vector2(0.5f, 0.5f), 4f);
            sprite.name = name;
            _objectsToDestroy.Add(sprite);
            return sprite;
        }
    }
}
