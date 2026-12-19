using System.Collections.Generic;
using NUnit.Framework;
using PartyWorld.UI;
using UnityEngine;

namespace PartyWorld.Tests
{
    /// <summary>메뉴 배치: 어떤 화면 크기에서도 밖으로 나가거나 서로 겹치지 않아야 한다</summary>
    public class MenuLayoutTests
    {
        [TestCase(1280, 720)]
        [TestCase(1920, 1080)]
        [TestCase(2560, 1080)]
        [TestCase(1024, 768)]
        [TestCase(960, 766)]
        [TestCase(844, 390)]
        [TestCase(667, 375)]
        [TestCase(640, 720)]
        [TestCase(768, 1024)]
        [TestCase(390, 844)]
        [TestCase(375, 667)]
        [TestCase(360, 560)]
        public void FitsAndDoesNotOverlap(int w, int h)
        {
            MenuLayout l = MenuLayout.Compute(w, h);
            var menu = new Dictionary<string, Rect>
            {
                { "Profile", l.Profile }, { "Settings", l.Settings }, { "Title", l.Title }, { "Character", l.Character },
                { "Play", l.Play }, { "Code", l.Code }, { "Enter", l.Enter }, { "Create", l.Create }, { "Note", l.Note },
                { "CardsLabel", l.CardsLabel }, { "Plaza", l.Plaza }, { "Footer", l.Footer },
            };
            for (int i = 0; i < l.Cards.Length; i++) menu["Card" + i] = l.Cards[i];
            Check(menu, w, h);
            Check(new Dictionary<string, Rect> { { "DressPanel", l.DressPanel }, { "DressCharacter", l.DressCharacter } }, w, h);

            // 꾸미기 버튼은 캐릭터 위에는 겹쳐도 되지만 다른 버튼과는 안 된다
            menu.Remove("Character");
            menu["Dress"] = l.Dress;
            Check(menu, w, h);

            // 오늘의 미션 판도 캐릭터 자리 위에 겹쳐 그린다 (다른 버튼·꾸미기와는 안 겹침)
            menu["Daily"] = l.Daily;
            Check(menu, w, h);
        }

        static void Check(Dictionary<string, Rect> rects, float w, float h)
        {
            var list = new List<KeyValuePair<string, Rect>>(rects);
            for (int i = 0; i < list.Count; i++)
            {
                Rect a = list[i].Value;
                Assert.IsTrue(a.width > 20f && a.height > 10f, $"{list[i].Key} 크기 {a}");
                Assert.IsTrue(a.xMin >= -0.5f && a.yMin >= -0.5f && a.xMax <= w + 0.5f && a.yMax <= h + 0.5f, $"{list[i].Key} 화면 밖 {a} ({w}x{h})");
                for (int j = i + 1; j < list.Count; j++)
                {
                    Rect b = list[j].Value;
                    bool overlap = a.xMin < b.xMax - 0.5f && b.xMin < a.xMax - 0.5f && a.yMin < b.yMax - 0.5f && b.yMin < a.yMax - 0.5f;
                    Assert.IsFalse(overlap, $"{list[i].Key} {a} 와 {list[j].Key} {b} 가 겹침 ({w}x{h})");
                }
            }
        }
    }
}
