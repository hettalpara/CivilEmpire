using CivilEmpire.Core;
using CivilEmpire.Multiplayer;
using NUnit.Framework;
using UnityEngine;

namespace CivilEmpire.Tests.EditMode
{
    public sealed class Phase11BPlayerSyncEditTests
    {
        [Test]
        public void RemoteAvatar_PreventsStaleSequenceOverwrite_AndSimProviderTracksMultiPeerTransformEvents()
        {
            var sim = new LocalSimulationMultiplayerProvider();
            Assert.IsFalse(sim.IsLiveNetworkProvider);

            var localProf = new PlayerOnlineProfile
            {
                playerId = "local_p_1",
                username = "HostEng",
                displayName = "Host Engineer",
                primaryProfession = WorkerProfession.CivilEngineer
            };
            sim.ConnectAndAuthenticate(localProf, string.Empty, (_, __) => { });

            // Invalid room join fails cleanly
            bool badRoomOk = true;
            sim.JoinRoom("NONEXISTENT-ROOM", string.Empty, (ok, _, __) => badRoomOk = ok);
            Assert.IsFalse(badRoomOk);

            MultiplayerSessionRoom room = null;
            sim.CreateRoom("Phase11B Edit Yard", false, string.Empty, 6, "global", (_, r, __) => room = r);
            Assert.IsNotNull(room);

            RoomMemberPresence joinedPeer = null;
            RoomAvatarTransformDto receivedDto = null;
            string leftId = null;
            sim.OnPeerJoined += p => joinedPeer = p;
            sim.OnRemoteTransformReceived += d => receivedDto = d;
            sim.OnPeerLeft += id => leftId = id;

            sim.SimulatePeerJoin(new RoomMemberPresence
            {
                playerId = "peer_02",
                displayName = "Tariq Mason",
                profession = "Mason",
                level = 3,
                x = 2f,
                y = 0.25f,
                z = -3f
            });
            Assert.IsNotNull(joinedPeer);
            Assert.AreEqual("peer_02", joinedPeer.playerId);

            sim.SimulatePeerTransform(new RoomAvatarTransformDto
            {
                roomId = room.roomId,
                playerId = "peer_02",
                x = 6f,
                y = 0.25f,
                z = 1f,
                rotY = 90f,
                speed = 5.2f,
                grounded = true,
                animState = "Walk",
                seqTick = 4
            });
            Assert.IsNotNull(receivedDto);
            Assert.AreEqual("Walk", receivedDto.animState);

            // Verify RemotePlayerAvatar sequence tick guard in EditMode GameObject
            var go = new GameObject("EditRemoteAvatar");
            try
            {
                var avatar = go.AddComponent<RemotePlayerAvatar>();
                avatar.Initialize(joinedPeer);
                avatar.ApplySnapshot(new RoomAvatarTransformDto { playerId = "peer_02", x = 8f, y = 0.25f, z = 2f, animState = "Run", seqTick = 10 });
                Assert.AreEqual("Run", avatar.CurrentAnimState);

                // Older seqTick (5 < 10) must be ignored
                avatar.ApplySnapshot(new RoomAvatarTransformDto { playerId = "peer_02", x = 0f, y = 0.25f, z = 0f, animState = "Idle", seqTick = 5 });
                Assert.AreEqual("Run", avatar.CurrentAnimState);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }

            sim.SimulatePeerLeave("peer_02");
            Assert.AreEqual("peer_02", leftId);
        }
    }
}
