using NUnit.Framework;
using Slipstream.Game;
using Slipstream.Sim;

namespace Slipstream.Tests
{
    public class RaceLoadingTests
    {
        [Test]
        public void TheCraftIsPlacedOnlyOnceItHasAPosition()
        {
            var state = new RaceState();
            const int entity = 10;

            Assert.IsFalse(RaceSession.IsCraftPlaced(null, entity));
            Assert.IsFalse(RaceSession.IsCraftPlaced(state, -1));
            Assert.IsFalse(RaceSession.IsCraftPlaced(state, EntityRecordTable.Records));

            state.Entities.SetX(entity, 1);
            Assert.IsTrue(RaceSession.IsCraftPlaced(state, entity));

            state.Entities.SetX(entity, 0);
            state.Entities.SetZ(entity, 1);
            Assert.IsTrue(RaceSession.IsCraftPlaced(state, entity), "any position word is enough");

            state.Entities.SetZ(entity, 0);
            Assert.IsFalse(RaceSession.IsCraftPlaced(state, entity));
        }

        [Test]
        public void AFrameIsPlayerPlacedOnlyWhenItsOwnRecordNamesThePositionedEntity()
        {
            var state = new RaceState();

            // stale pool data at the player's future entity index is not a spawned player
            state.Entities.SetX(10, 1);
            Assert.IsFalse(RaceSession.IsPlayerPlaced(state));

            state.Drivers.SetEntityHandle(RaceSimulation.PlayerRecord, EntityRecordTable.HandleOf(10));
            Assert.IsTrue(RaceSession.IsPlayerPlaced(state));

            state.Drivers.SetEntityHandle(RaceSimulation.PlayerRecord, EntityRecordTable.HandleOf(9));
            Assert.IsFalse(RaceSession.IsPlayerPlaced(state), "the handle names a different entity");
        }
    }
}
