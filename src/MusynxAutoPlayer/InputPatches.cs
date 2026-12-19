using System;
using System.Reflection;
using HarmonyLib;

namespace MusynxAutoPlayer
{
    internal static class InputPatches
    {
        private const BindingFlags StaticAll = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly FieldInfo ButtonTouchByTrack =
            typeof(TouchButtonClass).GetField("buttonTouchByTrack", StaticAll);
        private static readonly FieldInfo TouchResponse =
            typeof(TouchButtonClass).GetField("touchResponse", StaticAll);
        private static readonly FieldInfo TouchNumber =
            typeof(TouchButtonClass).GetField("touchNumber", StaticAll);
        private static readonly FieldInfo LastButtonDownNumber =
            typeof(TouchButtonClass).GetField("lastButtonDownNumber", StaticAll);

        /// <summary>
        /// 整体替换 TouchButtonClass.UpdateButtons()：
        /// 逻辑与原方法一致，只把虚拟轨道状态 OR 进真实输入——真实按键仍然有效，虚拟按键走完全相同的
        /// 原生链路（onScreen 保持 → 长按不丢；down → touchResponse.AddButton(i) → 键音 + JudgeCompensate 判定）。
        /// </summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(TouchButtonClass), "UpdateButtons")]
        public static bool UpdateButtons_Prefix()
        {
            AutoplayScheduler.Tick();

            ButtonStatus[] statuses = TouchButtonClass.ButtonStatusByTrack;
            TouchButtonClass.FingerTouch[] touches =
                (TouchButtonClass.FingerTouch[])ButtonTouchByTrack.GetValue(null);
            TouchButtonClass.ITouchResponse response =
                (TouchButtonClass.ITouchResponse)TouchResponse.GetValue(null);

            int num = 0;
            for (int i = 2; i < statuses.Length; i++)
            {
                statuses[i].UpdateWithSetting();
                bool stay = statuses[i].stay | AutoplayScheduler.IsVirtualStay(i);
                bool down = statuses[i].down | AutoplayScheduler.IsVirtualDown(i);
                if (touches != null && i < touches.Length && touches[i] != null)
                    touches[i].onScreen = stay;
                if (down && response != null)
                {
                    // 虚拟按键：动态改写 JudgeCompensate，让本音符 knockDistance 精确 = 目标判定距离（0=EX 满分 / 60ms=EXACT 降分）
                    if (AutoplayScheduler.IsVirtualDown(i))
                    {
                        long jc = AutoplayScheduler.Core.TargetInsertTime[i]
                                + AutoplayScheduler.Core.TargetDistance[i]
                                - AutoplayScheduler.LastPlayTicks;
                        AutoplayScheduler.Bridge.SetJudgeCompensate(jc);
                    }
                    response.AddButton(i);
                }
                if (stay) num++;
            }

            int last = (int)LastButtonDownNumber.GetValue(null);
            int tn = (int)TouchNumber.GetValue(null);
            TouchNumber.SetValue(null, tn + num - last);
            LastButtonDownNumber.SetValue(null, num);
            return false;
        }

        /// <summary>排行榜上传开关：关闭时拦截 SongInfoCore.UploadScore()。</summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(SongInfoCore), "UploadScore")]
        public static bool UploadScore_Prefix()
        {
            if (Plugin.UploadLeaderboard.Value) return true;
            Plugin.Log.LogInfo("Leaderboard upload suppressed by config.");
            return false;
        }
    }
}
