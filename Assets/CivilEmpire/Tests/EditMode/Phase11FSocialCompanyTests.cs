using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Multiplayer;
using CivilEmpire.Network;
using NUnit.Framework;
using UnityEngine;

namespace CivilEmpire.Tests.EditMode
{
    public sealed class Phase11FSocialCompanyTests
    {
        private const string TestAuthSlot = "test_phase11f_edit_auth";

        [TearDown]
        public void Cleanup()
        {
            new OnlineAuthSaveService().Delete(TestAuthSlot);
        }

        [Test]
        public void FriendsBlockingCompaniesChatRateLimitAndNotifications_WorkInSimulatedSandbox()
        {
            var host = new GameObject("Phase11FEditHost");
            try
            {
                var econ = host.AddComponent<PlayerEconomyManager>();
                econ.ResetForMode(GameModeType.Career);

                var api = host.AddComponent<BackendApiClient>();
                var auth = host.AddComponent<OnlineAuthService>();
                auth.ConfigureForTests(TestAuthSlot, api, econ);

                var mp = host.AddComponent<MultiplayerManager>();
                mp.SelectProvider(MultiplayerProviderKind.LocalSimulation, out _);

                var coop = host.AddComponent<CoopConstructionManager>();
                var social = host.AddComponent<SocialAndCompanyService>();
                social.ConfigureForTests(mp, api, auth, econ, coop);
                social.SeedSimulatedSocialState();

                Assert.IsTrue(social.IsSimulatedSandbox);

                // 1. Player search & seeded peers
                bool searchOk = false;
                social.SearchPlayers("Aria", (ok, _) => searchOk = ok);
                Assert.IsTrue(searchOk);
                Assert.GreaterOrEqual(social.SearchResults.Count, 2);

                // Self friend request rejected
                bool selfReqOk = true;
                social.SendFriendRequest(social.LocalPlayerId, (ok, _) => selfReqOk = ok);
                Assert.IsFalse(selfReqOk);

                // Send friend request & duplicate request rejection & cancel
                bool reqOk = false;
                social.SendFriendRequest("sim-peer-aria", (ok, _) => reqOk = ok);
                Assert.IsTrue(reqOk);
                Assert.AreEqual(1, social.OutgoingFriendRequests.Count);

                bool dupReqOk = true;
                social.SendFriendRequest("sim-peer-aria", (ok, _) => dupReqOk = ok);
                Assert.IsFalse(dupReqOk);

                string reqId = social.OutgoingFriendRequests[0].requestId;
                bool cancelOk = false;
                social.CancelFriendRequest(reqId, (ok, _) => cancelOk = ok);
                Assert.IsTrue(cancelOk);
                Assert.AreEqual(0, social.OutgoingFriendRequests.Count);

                // 2. Blocking stops friend requests and private DMs; unblock restores
                bool blockOk = false;
                social.BlockPlayer("sim-peer-marcus", "Spam guard test", (ok, _) => blockOk = ok);
                Assert.IsTrue(blockOk);
                Assert.AreEqual(1, social.BlockedPlayers.Count);

                bool blockedFriendReqOk = true;
                social.SendFriendRequest("sim-peer-marcus", (ok, _) => blockedFriendReqOk = ok);
                Assert.IsFalse(blockedFriendReqOk);

                bool blockedDmOk = true;
                social.SendChatMessage("Private", "sim-peer-marcus", "Should be blocked", (ok, _) => blockedDmOk = ok);
                Assert.IsFalse(blockedDmOk);

                bool unblockOk = false;
                social.UnblockPlayer("sim-peer-marcus", (ok, _) => unblockOk = ok);
                Assert.IsTrue(unblockOk);
                Assert.AreEqual(0, social.BlockedPlayers.Count);

                // 3. Company creation (Owner), duplicate company rejected, invite, leave guard
                bool cmpOk = false;
                social.CreateCompany("Apex Civil Ltd", "APX-1", "Commercial", "Test firm", (ok, _) => cmpOk = ok);
                Assert.IsTrue(cmpOk);
                Assert.IsNotNull(social.MyCompany);
                Assert.AreEqual("Owner", social.MyCompanyRole);
                Assert.AreEqual(1, social.CompanyMembers.Count);

                bool dupCmpOk = true;
                social.CreateCompany("Duplicate Ltd", "DUP-2", "Residential", "Invalid", (ok, _) => dupCmpOk = ok);
                Assert.IsFalse(dupCmpOk);

                bool invCmpOk = false;
                social.InviteToCompany("sim-peer-aria", "Engineer", (ok, _) => invCmpOk = ok);
                Assert.IsTrue(invCmpOk);

                // 4. Company chat authorized for member; blocked for foreign company ID
                bool nonMemberChatOk = true;
                social.SendChatMessage("Company", "foreign-company-id", "Forbidden", (ok, _) => nonMemberChatOk = ok);
                Assert.IsFalse(nonMemberChatOk);

                bool cmpChatOk = false;
                social.SendChatMessage("Company", social.MyCompany.companyId, "Team kick-off!", (ok, _) => cmpChatOk = ok);
                Assert.IsTrue(cmpChatOk);
                Assert.AreEqual(1, social.ActiveChatMessages.Count);

                // Rate limit check: 1 already sent -> 11 more allowed, 13th within 10s rejected
                for (int i = 0; i < 11; i++)
                {
                    bool okBurst = false;
                    social.SendChatMessage("Private", "sim-friend-elena", $"DM {i}", (ok, _) => okBurst = ok);
                    Assert.IsTrue(okBurst, $"Expected message #{i + 2} within burst cap to pass");
                }
                bool rateBlockedOk = true;
                social.SendChatMessage("Private", "sim-friend-elena", "Burst overflow", (ok, _) => rateBlockedOk = ok);
                Assert.IsFalse(rateBlockedOk);

                // 5. Notifications mark read & mark all read
                Assert.Greater(social.UnreadNotificationCount, 0);
                string firstNotifId = social.Notifications[0].notificationId;
                int beforeUnread = social.UnreadNotificationCount;
                social.MarkNotificationRead(firstNotifId);
                Assert.AreEqual(beforeUnread - 1, social.UnreadNotificationCount);
                social.MarkAllNotificationsRead();
                Assert.AreEqual(0, social.UnreadNotificationCount);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
