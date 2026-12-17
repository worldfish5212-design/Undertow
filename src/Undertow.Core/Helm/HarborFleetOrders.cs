using Undertow.Platform;
using Undertow.Stores;
using UnityEngine;

namespace Undertow.Helm
{
    public sealed partial class HarborFleetMenu
    {
        private FleetQuote quote;
        private string quotedName;
        private bool confirmingSale;

        private void ResetQuote() { quote = null; quotedName = null; confirmingSale = false; }

        private void DrawFleet()
        {
            if (owned != null)
            {
                DrawOwned();
                return;
            }
            GUILayout.Label(T("选择艇型", "Select a hull"));
            foreach (var spec in FleetDock.HullsFor(payer))
            {
                var label = spec.DisplayName + "     " + Money(spec.CommissionPriceMillions) + "     " +
                    T("军衔 ", "Rank ") + FleetDock.RequiredRank(spec);
                if (!GUILayout.Button(label)) continue;
                FleetResult result;
                if (payer.IsServer) result=FleetDock.Quote(payer,selectedPort,spec.Key,out quote);
                else { quote=new FleetQuote(payer,selectedPort,spec); result=FleetResult.Ready; }
                quotedName = result == FleetResult.Ready ? spec.DisplayName : null;
                status = result == FleetResult.Ready ? null : Message(result);
            }
            if (quote == null) return;
            GUILayout.Space(5);
            GUILayout.Label(quotedName + T(" · 初始库存", " · Initial stores"), heading);
            for (int i = 0; i < quote.Catalog.Lines.Count; i++) DrawStore(i);
        }

        private void DrawBill()
        {
            GUILayout.Label(T("艇价 ", "Hull ") + Money(quote.HullPrice) + "    " + T("库存 ", "Stores ") +
                Money(quote.LoadoutPrice) + "    " + T("合计 ", "Total ") + Money(quote.Total));
            var spec=SubmarineSpecs.Find(quote.Hull);
            float due=payer.IsServer ? FleetDock.FundingDue(payer,spec) : Mathf.Max(0f,spec.DonationRequiredMillions-remoteFunding);
            if (due>0 && GUILayout.Button(T("捐献阵营船厂筹建金  ","Fund faction shipyard  ")+Money(due)))
            {
                if (payer.IsServer) status=Message(FleetDock.Fund(payer,selectedPort,spec));
                else if (payer.Allocation>=due && !payer.HQ.NetworkpreventDonation)
                {
                    payer.CmdDonateFactionFunds(due);
                    RequestFleet(FleetAction.Status);
                }
                else status=Message(FleetResult.DonationUnavailable);
            }
            quote.ForwardPatrol=GUILayout.Toggle(quote.ForwardPatrol,T("前出巡逻 / 航母编队（取消为灰岬泊位）",
                "Forward patrol / carrier group (off for Greycape berth)"));
            bool affordable = payer.Allocation >= quote.Total;
            if (!affordable) GUILayout.Label(Message(FleetResult.Insufficient));
            GUI.enabled = affordable && due<=0;
            if (GUILayout.Button(T("确认购买并登艇", "Confirm purchase and board"), GUILayout.Height(34)))
            {
                if(payer.IsServer) Complete(FleetDock.Buy(quote));
                else RequestFleet(FleetAction.Buy);
            }
            GUI.enabled = true;
        }

        private void DrawStore(int index)
        {
            var stack = quote.Catalog.Lines[index];
            float price = quote.UnitPrice(index);
            int count = quote.Quantity(index);
            GUILayout.BeginHorizontal();
            GUILayout.Label(stack.Model, GUILayout.MinWidth(66));
            GUILayout.Label(price < 0f ? T("暂无单价", "Unpriced") : Money(price));
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && count > 0;
            if (GUILayout.Button("−", GUILayout.Width(34))) quote.SetQuantity(index, count - 1);
            GUI.enabled = enabled;
            GUILayout.Label(count + "/" + stack.Capacity, GUILayout.Width(48));
            GUI.enabled = enabled && count < stack.Capacity && price >= 0f;
            if (GUILayout.Button("+", GUILayout.Width(34))) quote.SetQuantity(index, count + 1);
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();
        }

        private void DrawOwned()
        {
            SubmarinePlatform live;
            var recovery = payer.IsServer ? DisconnectRecovery.StateForOwner(owned.Owner, out live) : remoteRecovery;
            string board = T("重新登艇", "Board owned submarine");
            if (recovery == RecoveryState.AiEscortPatrol)
            {
                GUILayout.Label(T("AI 托管巡航中（掉线接管）", "AI escort patrol (disconnect recovery)"));
                board = T("直接接管巡航艇", "Take over AI-patrolled boat");
            }
            else if (recovery == RecoveryState.ReturnedToDock)
            {
                GUILayout.Label(T("已安全回库（保留弹药与电量）", "Returned safely to dock (stores & power preserved)"));
                board = T("免费出港", "Re-deploy from dock (free)");
            }
            if (!payer.IsServer)
            {
                GUILayout.Label(T("我的潜艇  ","My submarine  ")+owned.Hull);
                if (GUILayout.Button(board)) RequestFleet(FleetAction.Board);
                return;
            }
            var spec = SubmarineSpecs.Find(owned.Hull);
            GUILayout.Space(5);
            GUILayout.Label(T("我的潜艇", "My submarine"), heading);
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label(spec == null ? owned.Hull : spec.DisplayName);
            GUILayout.Label(owned.Harbor + (owned.Slot >= 0 && owned.Slot < 3 ? " · " + T("泊位 ", "Berth ") + (char)('A' + owned.Slot) : ""));
            GUILayout.EndVertical();
            if (confirmingSale)
            {
                GUILayout.Label(T("出售后失去这艘艇，艇上库存不退款。艇价返还 ",
                    "Selling relinquishes this hull. Stores have no refund. Hull refund ") + Money(owned.HullPrice * .5f));
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(T("保留潜艇", "Keep submarine"),GUILayout.Height(34))) confirmingSale = false;
                GUILayout.Space(8);
                if (GUILayout.Button(T("确认出售", "Confirm sale"),GUILayout.Height(34))) Complete(FleetDock.Sell(payer, selectedPort, owned));
                GUILayout.EndHorizontal();
                return;
            }
            var helm = HelmStation.Instance;
            GUILayout.BeginHorizontal();
            if (helm && helm.Active)
            {
                if (GUILayout.Button(T("停泊并离艇", "Park and disembark"),GUILayout.Height(34))) Complete(FleetDock.Park(payer, selectedPort));
            }
            else if (GUILayout.Button(board,GUILayout.Height(34))) Complete(FleetDock.Board(payer, selectedPort, owned));
            if (GUILayout.Button(T("出售潜艇…", "Sell submarine…"),GUILayout.Width(120),GUILayout.Height(34))) confirmingSale = true;
            GUILayout.EndHorizontal();
        }

        private void Complete(FleetResult result)
        {
            string message = Message(result);
            if (result == FleetResult.Boarded || result == FleetResult.Bought)
            {
                var helm = HelmStation.Instance;
                Close();
                if (helm) helm.Say(message, message, 4f);
                GUIUtility.ExitGUI();
            }
            Refresh();
            status = message;
        }

        private static string Message(FleetResult result)
        {
            switch (result)
            {
                case FleetResult.Ready: return T("报价已就绪。", "Quote ready.");
                case FleetResult.Bought: return T("购艇完成。", "Purchase complete.");
                case FleetResult.Boarded: return T("已登艇。", "Back aboard.");
                case FleetResult.Sold: return T("潜艇已售出，退款已入账。", "Submarine sold. Refund credited.");
                case FleetResult.Parked: return T("潜艇已停泊，船籍与库存已保存。", "Submarine parked. Ownership and stores saved.");
                case FleetResult.RankRequired: return T("军衔不足。", "Higher rank required.");
                case FleetResult.FundingRequired: return T("请先完成本局阵营筹建捐献。","Fund your faction shipyard first.");
                case FleetResult.DonationUnavailable: return T("阵营捐献不可用或仍在冷却。","Faction donations are disabled or cooling down.");
                case FleetResult.Insufficient: return T("个人资金不足。", "Insufficient personal funds.");
                case FleetResult.NuclearLimit: return T("本方个人核动力艇名额已满。", "Faction limit for privately owned nuclear submarines reached.");
                case FleetResult.NotLocal: return T("请在单人任务选边后从出生界面进入。", "Join a faction in a single-player mission first.");
                case FleetResult.WrongFaction: return T("请选择本方基地与艇型。", "Select an allied base and hull.");
                case FleetResult.NoPort: return T("基地当前无法办理业务。", "Base unavailable.");
                case FleetResult.AlreadyOwned: return T("你已拥有一艘潜艇。", "You already own a submarine.");
                case FleetResult.NotOwned: return T("这艘艇不在你的名下。", "You do not own this submarine.");
                case FleetResult.OtherHarbor: return T("请选择这艘艇停放的友方基地。", "Select the friendly base where this submarine is parked.");
                case FleetResult.NoBerth: return T("暂无可用泊位。", "No free berth.");
                case FleetResult.AtSea: return T("潜艇需要靠泊才能办理。", "The submarine must be in port.");
                case FleetResult.Unpriced: return T("所选库存缺少可用单价。", "A selected store has no available price.");
                case FleetResult.Changed: return T("船籍或报价已变更，请重新选择。", "The register or quote changed. Select again.");
                case FleetResult.Busy: return T("上一项操作尚未完成。", "Another operation is in progress.");
                case FleetResult.SpawnFailed: return T("潜艇未能在该泊位出动。", "Could not deploy a submarine at this berth.");
                case FleetResult.SeatBusy: return T("当前无法接管艇长席。", "Helm seat unavailable.");
                default: return T("船籍或游戏账本读写失败，请检查存档。", "Could not access the fleet register or game ledger.");
            }
        }
    }
}
