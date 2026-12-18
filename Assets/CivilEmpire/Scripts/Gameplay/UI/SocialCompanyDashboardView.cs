using System;
using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Multiplayer;
using UnityEngine;
using UnityEngine.UI;

namespace CivilEmpire.UI
{
    /// <summary>
    /// Mobile-friendly Phase 11F Social & Companies Dashboard inside MultiplayerSessionPanel.
    /// Hosts all 8 required sections:
    /// Friends, Player Search, Company Dashboard, Company Members,
    /// Invitations, Private Chat, Project Chat, and Notifications.
    /// Explicitly distinguishes [LIVE BACKEND] vs [SIMULATED SANDBOX].
    /// </summary>
    public sealed class SocialCompanyDashboardView
    {
        public enum SocialInnerTab
        {
            Friends = 0,
            PlayerSearch = 1,
            CompanyDashboard = 2,
            CompanyMembers = 3,
            Invitations = 4,
            PrivateChat = 5,
            ProjectChat = 6,
            Notifications = 7
        }

        private readonly SocialAndCompanyService _social;
        private readonly MultiplayerManager _mp;
        private readonly CoopConstructionManager _coop;
        private readonly Action<string> _setBanner;
        private readonly Action<MultiplayerSessionPanel.MultiSubTab> _navigateSubTab;
        private readonly Action _rebuildParent;

        private SocialInnerTab _innerTab = SocialInnerTab.Friends;
        private string _searchQuery = string.Empty;
        private string _newCmpName = "Skyline Builders Co";
        private string _newCmpLogo = "SKY-01";
        private string _newCmpSpec = "Commercial & Mixed-Use";
        private string _newCmpDesc = "Licensed multiplayer construction firm.";
        private string _invitePlayerId = string.Empty;
        private string _inviteRole = "Engineer";
        private string _chatDraft = string.Empty;
        private string _projectChatType = "Company"; // Company | CoopProject | Session
        private string _projectChatTarget = string.Empty;
        private string _assignProjectId = string.Empty;

        public SocialInnerTab ActiveInnerTab => _innerTab;

        public SocialCompanyDashboardView(
            SocialAndCompanyService social,
            MultiplayerManager mp,
            CoopConstructionManager coop,
            Action<string> setBanner,
            Action<MultiplayerSessionPanel.MultiSubTab> navigateSubTab,
            Action rebuildParent)
        {
            _social = social;
            _mp = mp;
            _coop = coop;
            _setBanner = setBanner;
            _navigateSubTab = navigateSubTab;
            _rebuildParent = rebuildParent;
        }

        public void OpenInnerTab(SocialInnerTab tab)
        {
            _innerTab = tab;
            _rebuildParent?.Invoke();
        }

        public void BuildSocialUI(Transform body)
        {
            if (_social == null)
            {
                UIBuilderHelper.CreateText("NoSocialSvc", body, "SocialAndCompanyService unavailable.", 15, new Color(1f, 0.55f, 0.55f));
                return;
            }

            if (_social.IsSimulatedSandbox && _social.SearchResults.Count == 0 && _social.Friends.Count == 0)
            {
                _social.SeedSimulatedSocialState();
            }

            // Mode strip
            var modeBar = UIBuilderHelper.CreatePanel("SocialModeStrip", body,
                _social.IsSimulatedSandbox ? new Color(0.38f, 0.25f, 0.08f, 0.96f) : new Color(0.08f, 0.30f, 0.24f, 0.96f),
                new Vector2(0.005f, 0.90f), new Vector2(0.995f, 0.99f), Vector2.zero, Vector2.zero);
            string modeTxt = _social.IsSimulatedSandbox
                ? "[SIMULATED SANDBOX] Friends, Companies, Chat & Notifications running locally without server persistence."
                : $"[LIVE BACKEND] Social & Companies synced as {_social.LocalPlayerName} | Unread Alerts: {_social.UnreadNotificationCount}";
            var mTxt = UIBuilderHelper.CreateText("SocialModeTxt", modeBar, modeTxt, 12, Color.white);
            var mRt = mTxt.GetComponent<RectTransform>();
            mRt.anchorMin = new Vector2(0.01f, 0f);
            mRt.anchorMax = new Vector2(0.84f, 1f);
            mRt.offsetMin = Vector2.zero;
            mRt.offsetMax = Vector2.zero;

            var syncBtn = UIBuilderHelper.CreateButton("SyncSocialBtn", modeBar, _social.IsLoading ? "Loading..." : "Sync Social",
                new Color(0.18f, 0.44f, 0.68f), () =>
                {
                    _social.RefreshAll((_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                }, 12);
            var sRt = syncBtn.GetComponent<RectTransform>();
            sRt.anchorMin = new Vector2(0.85f, 0.1f);
            sRt.anchorMax = new Vector2(0.99f, 0.9f);
            sRt.offsetMin = Vector2.zero;
            sRt.offsetMax = Vector2.zero;

            // 8-Tab strip
            var tabs = UIBuilderHelper.CreatePanel("SocialInnerTabs", body, new Color(0.12f, 0.16f, 0.22f, 1f),
                new Vector2(0.005f, 0.80f), new Vector2(0.995f, 0.89f), Vector2.zero, Vector2.zero);
            var hlg = tabs.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 3;
            hlg.padding = new RectOffset(4, 4, 3, 3);
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            int invCount = _social.IncomingFriendRequests.Count + _social.IncomingCompanyInvitations.Count;
            AddInnerBtn(tabs, $"Friends ({_social.Friends.Count})", SocialInnerTab.Friends);
            AddInnerBtn(tabs, "Search", SocialInnerTab.PlayerSearch);
            AddInnerBtn(tabs, "Company", SocialInnerTab.CompanyDashboard);
            AddInnerBtn(tabs, $"Members ({_social.CompanyMembers.Count})", SocialInnerTab.CompanyMembers);
            AddInnerBtn(tabs, invCount > 0 ? $"Invites ({invCount})" : "Invites", SocialInnerTab.Invitations);
            AddInnerBtn(tabs, _social.ActiveChatUnreadCount > 0 ? $"DM Chat ({_social.ActiveChatUnreadCount})" : "DM Chat", SocialInnerTab.PrivateChat);
            AddInnerBtn(tabs, "Team Chat", SocialInnerTab.ProjectChat);
            AddInnerBtn(tabs, _social.UnreadNotificationCount > 0 ? $"Alerts ({_social.UnreadNotificationCount})" : "Alerts", SocialInnerTab.Notifications);

            var content = UIBuilderHelper.CreatePanel("SocialInnerBody", body, new Color(0.08f, 0.11f, 0.16f, 0.7f),
                new Vector2(0.005f, 0.01f), new Vector2(0.995f, 0.79f), Vector2.zero, Vector2.zero);

            switch (_innerTab)
            {
                case SocialInnerTab.Friends: BuildFriends(content); break;
                case SocialInnerTab.PlayerSearch: BuildPlayerSearch(content); break;
                case SocialInnerTab.CompanyDashboard: BuildCompanyDashboard(content); break;
                case SocialInnerTab.CompanyMembers: BuildCompanyMembers(content); break;
                case SocialInnerTab.Invitations: BuildInvitations(content); break;
                case SocialInnerTab.PrivateChat: BuildPrivateChat(content); break;
                case SocialInnerTab.ProjectChat: BuildProjectChat(content); break;
                case SocialInnerTab.Notifications: BuildNotifications(content); break;
            }
        }

        private void BuildFriends(Transform content)
        {
            var col = UIBuilderHelper.CreateScrollColumn("FriendsCol", content, new Vector2(0.01f, 0.01f), new Vector2(0.99f, 0.99f), 6);
            AddHdr(col, "FRIENDS & PRESENCE");
            if (_social.Friends.Count == 0)
            {
                AddText("NoFriends", col, "No friends yet. Use the Search tab to find builders and send friend requests.", 13, Color.gray, 34f);
            }
            foreach (var f in _social.Friends)
            {
                string dot = f.presenceState == "InSession" ? "<color=#34D399>[IN-GAME]</color>"
                    : (f.presenceState == "Online" ? "<color=#60A5FA>[ONLINE]</color>" : "<color=#9CA3AF>[OFFLINE]</color>");
                AddText($"Fr_{f.playerId}", col,
                    $"{dot} <b>{f.displayName}</b> (LVL {f.level} • {f.profession}) | ID: {f.playerId}",
                    12, Color.white, 28f);

                AddBtn($"ChatFr_{f.playerId}", col, $"Open Private Chat with {f.displayName}", new Color(0.18f, 0.46f, 0.68f), () =>
                {
                    _social.SelectAndLoadChat("Private", f.playerId, (_, __) => OpenInnerTab(SocialInnerTab.PrivateChat));
                }, 11, 26f);

                if (_mp?.ActiveRoom != null)
                {
                    AddBtn($"InvSess_{f.playerId}", col, $"Invite to Session ({_mp.ActiveRoom.roomName})", new Color(0.18f, 0.56f, 0.34f), () =>
                    {
                        _social.InviteFriendToActivity(f.playerId, "Session", _mp.ActiveRoom.roomId, "Worker", (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                    }, 11, 26f);
                }
                if (_coop?.ActiveProject != null)
                {
                    AddBtn($"InvCoop_{f.playerId}", col, $"Invite to Co-op Project ({_coop.ActiveProject.projectName})", new Color(0.24f, 0.50f, 0.30f), () =>
                    {
                        _social.InviteFriendToActivity(f.playerId, "CoopProject", _coop.ActiveProject.projectId, "Worker", (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                    }, 11, 26f);
                }
                AddBtn($"RemFr_{f.playerId}", col, "Remove Friend", new Color(0.48f, 0.28f, 0.20f), () =>
                {
                    _social.RemoveFriend(f.playerId, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                }, 11, 24f);
                AddBtn($"BlkFr_{f.playerId}", col, "Block Player", new Color(0.62f, 0.18f, 0.18f), () =>
                {
                    _social.BlockPlayer(f.playerId, "Blocked from Friends list", (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                }, 11, 24f);
            }

            if (_social.BlockedPlayers.Count > 0)
            {
                AddHdr(col, "BLOCKED PLAYERS");
                foreach (var b in _social.BlockedPlayers)
                {
                    AddBtn($"Unblk_{b.playerId}", col, $"Unblock {b.displayName} ({b.playerId})", new Color(0.32f, 0.36f, 0.42f), () =>
                    {
                        _social.UnblockPlayer(b.playerId, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                    }, 11, 26f);
                }
            }
        }

        private void BuildPlayerSearch(Transform content)
        {
            var left = UIBuilderHelper.CreateScrollColumn("SrchL", content, new Vector2(0.005f, 0.01f), new Vector2(0.38f, 0.99f), 6);
            var right = UIBuilderHelper.CreateScrollColumn("SrchR", content, new Vector2(0.39f, 0.01f), new Vector2(0.995f, 0.99f), 6);

            AddHdr(left, "FIND PLAYERS");
            var qIn = AddInput(left, "Username or Player ID...", _searchQuery);
            qIn.onValueChanged.AddListener(v => _searchQuery = v);
            AddBtn("RunPlayerSearch", left, "Search Public Profiles", new Color(0.18f, 0.50f, 0.72f), () =>
            {
                _social.SearchPlayers(_searchQuery, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
            }, 12, 32f);

            AddHdr(right, "PUBLIC BUILDER DIRECTORY");
            if (_social.SearchResults.Count == 0)
            {
                AddText("NoSearch", right, "Enter a search query or click Search Public Profiles.", 13, Color.gray, 30f);
                return;
            }
            foreach (var p in _social.SearchResults)
            {
                string tag = p.isSimulated ? "[SIM]" : "[LIVE]";
                AddText($"Sr_{p.playerId}", right,
                    $"{tag} <b>{p.displayName}</b> (LVL {p.level} • {p.primaryProfession}) [{p.presenceState}]\nCompany: {p.companyName} | ID: {p.playerId}",
                    12, Color.white, 34f);

                if (!p.isBlocked && !p.isFriend)
                {
                    AddBtn($"AddFr_{p.playerId}", right, $"Send Friend Request to {p.displayName}", new Color(0.18f, 0.56f, 0.34f), () =>
                    {
                        _social.SendFriendRequest(p.playerId, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                    }, 11, 26f);
                }
                if (_social.MyCompany != null && !p.isBlocked)
                {
                    AddBtn($"InvCmp_{p.playerId}", right, $"Invite to Company ({_social.MyCompany.name})", new Color(0.24f, 0.44f, 0.66f), () =>
                    {
                        _social.InviteToCompany(p.playerId, _inviteRole, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                    }, 11, 26f);
                }
            }
        }

        private void BuildCompanyDashboard(Transform content)
        {
            var left = UIBuilderHelper.CreateScrollColumn("CmpL", content, new Vector2(0.005f, 0.01f), new Vector2(0.49f, 0.99f), 6);
            var right = UIBuilderHelper.CreateScrollColumn("CmpR", content, new Vector2(0.50f, 0.01f), new Vector2(0.995f, 0.99f), 6);

            if (_social.MyCompany == null)
            {
                AddHdr(left, "CREATE CONSTRUCTION COMPANY");
                AddInput(left, "Company Name...", _newCmpName).onValueChanged.AddListener(v => _newCmpName = v);
                AddInput(left, "Logo Code (e.g. CIV-01)...", _newCmpLogo).onValueChanged.AddListener(v => _newCmpLogo = v);
                AddInput(left, "Specialization...", _newCmpSpec).onValueChanged.AddListener(v => _newCmpSpec = v);
                AddInput(left, "Description...", _newCmpDesc).onValueChanged.AddListener(v => _newCmpDesc = v);
                AddBtn("CreateCmpBtn", left, "Establish Construction Company", new Color(0.18f, 0.58f, 0.34f), () =>
                {
                    _social.CreateCompany(_newCmpName, _newCmpLogo, _newCmpSpec, _newCmpDesc, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                }, 12, 34f);

                AddHdr(right, "NO ACTIVE COMPANY");
                AddText("NoCmpTxt", right, "Create your own company on the left or accept a pending company invitation under Invites.", 13, Color.gray, 44f);
                return;
            }

            var c = _social.MyCompany;
            AddHdr(left, $"COMPANY OVERVIEW [{c.logoCode}]");
            AddText("CmpInfo", left,
                $"<b>{c.name}</b> ({c.specialization})\nOwner: {c.ownerName} | Your Role: <b>{_social.MyCompanyRole}</b>\nMembers: {_social.CompanyMembers.Count} | Reputation: <b>{c.reputationScore:F2}/5.0</b>\nCompleted Co-op Projects: {c.completedProjectsCount} | Contracts: {c.completedContractsCount}\n\"{c.description}\"",
                12, Color.white, 92f);

            AddBtn("OpenCmpChatBtn", left, "Open Company Group Chat", new Color(0.20f, 0.46f, 0.70f), () =>
            {
                _projectChatType = "Company";
                _projectChatTarget = c.companyId;
                _social.SelectAndLoadChat("Company", c.companyId, (_, __) => OpenInnerTab(SocialInnerTab.ProjectChat));
            }, 12, 30f);

            AddBtn("LeaveCmpBtn", left, "Leave Company", new Color(0.60f, 0.22f, 0.22f), () =>
            {
                _social.LeaveCompany((_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
            }, 11, 28f);

            AddHdr(right, "ASSIGN MEMBER TO CO-OP PROJECT");
            if (_coop != null && _coop.Projects.Count > 0)
            {
                if (string.IsNullOrEmpty(_assignProjectId)) _assignProjectId = _coop.Projects[0].projectId;
                AddText("AssProjId", right, $"Active Project: <b>{_assignProjectId}</b>", 12, Color.white, 24f);
                foreach (var m in _social.CompanyMembers)
                {
                    if (m.playerId == _social.LocalPlayerId) continue;
                    AddBtn($"Ass_{m.playerId}", right, $"Assign {m.username} ({m.role}) to Project", new Color(0.20f, 0.48f, 0.38f), () =>
                    {
                        _social.AssignMemberToCoopProject(_assignProjectId, m.playerId, "Engineer", (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                    }, 11, 26f);
                }
            }
            else
            {
                AddText("NoProjAss", right, "Create a Co-op Project in the Co-op Projects tab first to assign company staff.", 12, Color.gray, 36f);
            }
        }

        private void BuildCompanyMembers(Transform content)
        {
            var left = UIBuilderHelper.CreateScrollColumn("MemL", content, new Vector2(0.005f, 0.01f), new Vector2(0.42f, 0.99f), 6);
            var right = UIBuilderHelper.CreateScrollColumn("MemR", content, new Vector2(0.43f, 0.01f), new Vector2(0.995f, 0.99f), 6);

            AddHdr(left, "INVITE MEMBER BY ID");
            AddInput(left, "Target Player ID...", _invitePlayerId).onValueChanged.AddListener(v => _invitePlayerId = v);
            AddBtn("CycleRoleBtn", left, $"Proposed Role: {_inviteRole} (Tap to Cycle)", new Color(0.22f, 0.36f, 0.56f), () =>
            {
                _inviteRole = _inviteRole == "Worker" ? "Supervisor"
                    : (_inviteRole == "Supervisor" ? "Engineer"
                    : (_inviteRole == "Engineer" ? "Manager"
                    : (_inviteRole == "Manager" ? "Director" : "Worker")));
                _rebuildParent?.Invoke();
            }, 11, 28f);
            AddBtn("SendCmpInvBtn", left, "Send Company Invite", new Color(0.18f, 0.56f, 0.34f), () =>
            {
                _social.InviteToCompany(_invitePlayerId, _inviteRole, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
            }, 12, 32f);

            AddHdr(right, $"COMPANY ROSTER ({_social.CompanyMembers.Count})");
            if (_social.MyCompany == null) { AddText("NoMemCmp", right, "Not in a company.", 13, Color.gray, 30f); return; }

            foreach (var m in _social.CompanyMembers)
            {
                AddText($"Mem_{m.playerId}", right,
                    $"<b>{m.username}</b> [{m.role}] • {m.profession} (LVL {m.level}) [{m.presenceState}]",
                    12, Color.white, 26f);

                if (m.playerId != _social.LocalPlayerId && (_social.MyCompanyRole == "Owner" || _social.MyCompanyRole == "Director") && m.role != "Owner")
                {
                    AddBtn($"Prom_{m.playerId}", right, "Promote to Manager", new Color(0.22f, 0.44f, 0.66f), () =>
                    {
                        _social.ChangeMemberRole(m.playerId, "Manager", (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                    }, 11, 24f);
                    AddBtn($"RemM_{m.playerId}", right, "Remove Member", new Color(0.58f, 0.24f, 0.24f), () =>
                    {
                        _social.RemoveMember(m.playerId, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                    }, 11, 24f);
                    if (_social.MyCompanyRole == "Owner")
                    {
                        AddBtn($"Own_{m.playerId}", right, $"Transfer Ownership to {m.username}", new Color(0.62f, 0.42f, 0.14f), () =>
                        {
                            _social.TransferOwnership(m.playerId, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                        }, 11, 24f);
                    }
                }
            }
        }

        private void BuildInvitations(Transform content)
        {
            var col = UIBuilderHelper.CreateScrollColumn("InvCol", content, new Vector2(0.01f, 0.01f), new Vector2(0.99f, 0.99f), 6);
            AddHdr(col, "INCOMING FRIEND REQUESTS");
            if (_social.IncomingFriendRequests.Count == 0) AddText("NoFrIn", col, "No pending incoming friend requests.", 12, Color.gray, 24f);
            foreach (var r in _social.IncomingFriendRequests)
            {
                AddText($"FrIn_{r.requestId}", col, $"From <b>{r.requesterName}</b> ({r.requesterId})", 12, Color.white, 24f);
                AddBtn($"AccFr_{r.requestId}", col, "Accept Friend", new Color(0.18f, 0.56f, 0.34f), () =>
                {
                    _social.RespondFriendRequest(r.requestId, true, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                }, 11, 26f);
                AddBtn($"RejFr_{r.requestId}", col, "Reject Friend Request", new Color(0.58f, 0.22f, 0.22f), () =>
                {
                    _social.RespondFriendRequest(r.requestId, false, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                }, 11, 24f);
            }

            AddHdr(col, "OUTGOING FRIEND REQUESTS");
            foreach (var r in _social.OutgoingFriendRequests)
            {
                AddText($"FrOut_{r.requestId}", col, $"Sent to <b>{r.recipientName}</b> [{r.status}]", 12, new Color(0.84f, 0.92f, 1f), 22f);
                AddBtn($"CanFr_{r.requestId}", col, "Cancel Request", new Color(0.45f, 0.30f, 0.22f), () =>
                {
                    _social.CancelFriendRequest(r.requestId, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                }, 11, 24f);
            }

            AddHdr(col, "COMPANY INVITATIONS");
            if (_social.IncomingCompanyInvitations.Count == 0) AddText("NoCmpIn", col, "No pending company invitations.", 12, Color.gray, 24f);
            foreach (var inv in _social.IncomingCompanyInvitations)
            {
                AddText($"CInv_{inv.invitationId}", col, $"<b>{inv.companyName}</b> — Role: {inv.proposedRole} (from {inv.inviterName})", 12, Color.white, 26f);
                AddBtn($"AccC_{inv.invitationId}", col, "Accept Company Invite", new Color(0.18f, 0.56f, 0.34f), () =>
                {
                    _social.RespondCompanyInvitation(inv.invitationId, true, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                }, 11, 26f);
                AddBtn($"RejC_{inv.invitationId}", col, "Reject", new Color(0.58f, 0.22f, 0.22f), () =>
                {
                    _social.RespondCompanyInvitation(inv.invitationId, false, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                }, 11, 24f);
            }
        }

        private void BuildPrivateChat(Transform content)
        {
            var left = UIBuilderHelper.CreateScrollColumn("DmL", content, new Vector2(0.005f, 0.01f), new Vector2(0.32f, 0.99f), 6);
            var right = UIBuilderHelper.CreateScrollColumn("DmR", content, new Vector2(0.33f, 0.01f), new Vector2(0.995f, 0.99f), 6);

            AddHdr(left, "DIRECT MESSAGES");
            foreach (var f in _social.Friends)
            {
                bool active = _social.ActiveChatChannelType == "Private" && _social.ActiveChatTargetId == f.playerId;
                AddBtn($"DmSel_{f.playerId}", left, $"{f.displayName} [{f.presenceState}]",
                    active ? new Color(0.18f, 0.50f, 0.72f) : new Color(0.16f, 0.22f, 0.30f), () =>
                    {
                        _social.SelectAndLoadChat("Private", f.playerId, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                    }, 11, 28f);
            }

            string targetName = _social.ActiveChatChannelType == "Private" ? _social.ActiveChatTargetId : "(Select a friend)";
            AddHdr(right, $"PRIVATE CHAT: {targetName} (Unread: {_social.ActiveChatUnreadCount})");
            RenderChatPane(right, "Private", _social.ActiveChatTargetId);
        }

        private void BuildProjectChat(Transform content)
        {
            var left = UIBuilderHelper.CreateScrollColumn("GrpL", content, new Vector2(0.005f, 0.01f), new Vector2(0.34f, 0.99f), 6);
            var right = UIBuilderHelper.CreateScrollColumn("GrpR", content, new Vector2(0.35f, 0.01f), new Vector2(0.995f, 0.99f), 6);

            AddHdr(left, "GROUP & PROJECT CHANNELS");
            if (_social.MyCompany != null)
            {
                AddBtn("GrpCmp", left, $"Company: {_social.MyCompany.name}", new Color(0.20f, 0.44f, 0.68f), () =>
                {
                    _projectChatType = "Company";
                    _projectChatTarget = _social.MyCompany.companyId;
                    _social.SelectAndLoadChat("Company", _projectChatTarget, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                }, 11, 28f);
            }
            if (_coop != null)
            {
                foreach (var p in _coop.Projects)
                {
                    AddBtn($"GrpPr_{p.projectId}", left, $"Co-op: {p.projectName}", new Color(0.18f, 0.48f, 0.38f), () =>
                    {
                        _projectChatType = "CoopProject";
                        _projectChatTarget = p.projectId;
                        _social.SelectAndLoadChat("CoopProject", p.projectId, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                    }, 11, 28f);
                }
            }
            if (_mp?.ActiveRoom != null)
            {
                AddBtn("GrpRoom", left, $"Session: {_mp.ActiveRoom.roomName}", new Color(0.30f, 0.40f, 0.56f), () =>
                {
                    _projectChatType = "Session";
                    _projectChatTarget = _mp.ActiveRoom.roomId;
                    _social.SelectAndLoadChat("Session", _projectChatTarget, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                }, 11, 28f);
            }

            AddHdr(right, $"CHANNEL: {_projectChatType} ({_projectChatTarget})");
            RenderChatPane(right, _projectChatType, _projectChatTarget);
        }

        private void RenderChatPane(Transform right, string chType, string targetId)
        {
            if (string.IsNullOrEmpty(targetId))
            {
                AddText("EmptyChatTarget", right, "Select a conversation channel on the left to load history.", 12, Color.gray, 28f);
                return;
            }

            var inField = AddInput(right, "Type message (max 500 chars)...", _chatDraft);
            inField.onValueChanged.AddListener(v => _chatDraft = v);
            AddBtn("SendChatBtn", right, "Send Message", new Color(0.18f, 0.58f, 0.34f), () =>
            {
                string txt = _chatDraft;
                _chatDraft = string.Empty;
                _social.SendChatMessage(chType, targetId, txt, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
            }, 12, 30f);

            AddBtn("MarkChatReadBtn", right, "Mark Read & Refresh", new Color(0.20f, 0.40f, 0.60f), () =>
            {
                _social.MarkActiveChatRead((_, __) => _social.FetchChatHistory(chType, targetId, (___, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); }));
            }, 11, 26f);

            if (_social.ActiveChatMessages.Count == 0)
            {
                AddText("NoMsgsYet", right, "No messages in this channel yet.", 12, Color.gray, 26f);
            }
            for (int i = _social.ActiveChatMessages.Count - 1; i >= 0; i--)
            {
                var m = _social.ActiveChatMessages[i];
                AddText($"Msg_{m.messageId}", right,
                    $"<b>{m.senderName}</b> [{m.deliveryStatus}]: {m.content}",
                    12, m.senderId == _social.LocalPlayerId ? new Color(0.84f, 0.96f, 1f) : Color.white, 26f);
                if (m.senderId != _social.LocalPlayerId)
                {
                    AddBtn($"Rep_{m.messageId}", right, $"Report Message ({m.senderName})", new Color(0.46f, 0.24f, 0.20f), () =>
                    {
                        _social.ReportMessage(m.messageId, "Abusive or spam chat message", (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                    }, 10, 22f);
                }
            }
        }

        private void BuildNotifications(Transform content)
        {
            var col = UIBuilderHelper.CreateScrollColumn("NotifCol", content, new Vector2(0.01f, 0.01f), new Vector2(0.99f, 0.99f), 6);
            AddHdr(col, $"NOTIFICATION CENTER (UNREAD: {_social.UnreadNotificationCount})");
            AddBtn("MarkAllReadBtn", col, "Mark All Notifications Read", new Color(0.20f, 0.46f, 0.68f), () =>
            {
                _social.MarkAllNotificationsRead((_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
            }, 12, 30f);

            if (_social.Notifications.Count == 0)
            {
                AddText("NoNotifs", col, "You're all caught up — no notifications.", 13, Color.gray, 30f);
                return;
            }
            foreach (var n in _social.Notifications)
            {
                string badge = n.isRead ? "[READ]" : "<color=#FBBF24>[UNREAD]</color>";
                AddText($"N_{n.notificationId}", col,
                    $"{badge} [{n.category}] <b>{n.title}</b>\n{n.message}",
                    12, n.isRead ? new Color(0.75f, 0.80f, 0.86f) : Color.white, 34f);

                if (!n.isRead)
                {
                    AddBtn($"Rd_{n.notificationId}", col, "Mark Read", new Color(0.18f, 0.52f, 0.36f), () =>
                    {
                        _social.MarkNotificationRead(n.notificationId, (_, msg) => { _setBanner?.Invoke(msg); _rebuildParent?.Invoke(); });
                    }, 11, 24f);
                }
                AddBtn($"Go_{n.notificationId}", col, $"Open {n.targetRoute}", new Color(0.22f, 0.38f, 0.58f), () =>
                {
                    if (n.targetRoute == "CoopProjects") _navigateSubTab?.Invoke(MultiplayerSessionPanel.MultiSubTab.CoopProjects);
                    else if (n.targetRoute == "Trading") _navigateSubTab?.Invoke(MultiplayerSessionPanel.MultiSubTab.PlayerTrading);
                    else if (n.targetRoute == "SessionBrowser") _navigateSubTab?.Invoke(MultiplayerSessionPanel.MultiSubTab.SessionBrowser);
                    else if (n.targetRoute == "Invitations") OpenInnerTab(SocialInnerTab.Invitations);
                    else if (n.targetRoute == "PrivateChat") OpenInnerTab(SocialInnerTab.PrivateChat);
                    else if (n.targetRoute == "CompanyMembers") OpenInnerTab(SocialInnerTab.CompanyMembers);
                    else OpenInnerTab(SocialInnerTab.Friends);
                }, 11, 24f);
            }
        }

        private void AddInnerBtn(Transform parent, string label, SocialInnerTab tab)
        {
            bool active = _innerTab == tab;
            var btn = UIBuilderHelper.CreateButton($"SocTab_{tab}", parent, label,
                active ? new Color(0.16f, 0.50f, 0.72f) : new Color(0.16f, 0.22f, 0.30f),
                () => OpenInnerTab(tab), 10);
            btn.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
        }

        private static void AddHdr(Transform p, string t)
        {
            var txt = UIBuilderHelper.CreateText($"H_{t}", p, t, 13, new Color(0.95f, 0.84f, 0.35f));
            txt.gameObject.AddComponent<LayoutElement>().minHeight = 22f;
        }

        private static void AddText(string name, Transform p, string t, int size, Color c, float h)
        {
            var txt = UIBuilderHelper.CreateText(name, p, t, size, c);
            txt.gameObject.AddComponent<LayoutElement>().minHeight = h;
        }

        private static Button AddBtn(string name, Transform p, string label, Color col, UnityEngine.Events.UnityAction onClick, int size = 12, float h = 30f)
        {
            var b = UIBuilderHelper.CreateButton(name, p, label, col, onClick, size);
            b.gameObject.AddComponent<LayoutElement>().minHeight = h;
            return b;
        }

        private static InputField AddInput(Transform p, string placeholder, string val)
        {
            var f = UIBuilderHelper.CreateInputField($"In_{placeholder}", p, placeholder, val, 12);
            f.gameObject.AddComponent<LayoutElement>().minHeight = 28f;
            return f;
        }
    }
}
