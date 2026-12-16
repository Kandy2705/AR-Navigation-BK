using System;
using System.Collections.Generic;
using ARNavB9V2.Reliability;
using NUnit.Framework;

namespace ARNavB9V2.Tests
{
    /// <summary>
    /// The HARMONY finite-state machine: GPS -> PDR entry -> VPS scan -> indoor VPS -> PDR exit -> GPS, with the
    /// recovery state VpsFailed. Every pair of states is checked against the allowed-transition table.
    /// </summary>
    public sealed class B9NavigationStateMachineTests
    {
        private static readonly Dictionary<B9NavigationState, B9NavigationState[]> Allowed =
            new Dictionary<B9NavigationState, B9NavigationState[]>
            {
                [B9NavigationState.OutdoorGps] = new[] { B9NavigationState.EnteringWithPdr },
                [B9NavigationState.EnteringWithPdr] = new[]
                    { B9NavigationState.OutdoorGps, B9NavigationState.VpsScanning },
                [B9NavigationState.VpsScanning] = new[]
                    { B9NavigationState.IndoorVps, B9NavigationState.VpsFailed, B9NavigationState.OutdoorGps },
                [B9NavigationState.VpsFailed] = new[]
                    { B9NavigationState.VpsScanning, B9NavigationState.IndoorVps, B9NavigationState.OutdoorGps },
                [B9NavigationState.IndoorVps] = new[] { B9NavigationState.ExitingWithPdr },
                [B9NavigationState.ExitingWithPdr] = new[] { B9NavigationState.OutdoorGps },
            };

        [Test]
        public void NewMachine_StartsOutdoorOnGps()
        {
            Assert.AreEqual(B9NavigationState.OutdoorGps, new B9NavigationStateMachine().Current);
        }

        [Test]
        public void TryTransition_AcceptsExactlyTheTransitionsOfTheTable()
        {
            var states = (B9NavigationState[])Enum.GetValues(typeof(B9NavigationState));
            int accepted = 0;
            foreach (B9NavigationState from in states)
            {
                foreach (B9NavigationState to in states)
                {
                    B9NavigationStateMachine machine = MachineIn(from);
                    bool expected = Array.IndexOf(Allowed[from], to) >= 0;

                    Assert.AreEqual(expected, machine.TryTransition(to), $"{from} -> {to}");
                    Assert.AreEqual(expected ? to : from, machine.Current, $"state after {from} -> {to}");
                    if (expected)
                        accepted++;
                }
            }

            Assert.AreEqual(11, accepted, "the table has eleven legal transitions");
        }

        [Test]
        public void TryTransition_ToTheCurrentState_IsRejected()
        {
            var machine = new B9NavigationStateMachine();

            Assert.IsFalse(machine.TryTransition(B9NavigationState.OutdoorGps));
        }

        [Test]
        public void TryTransition_UnknownState_IsRejected()
        {
            var machine = new B9NavigationStateMachine();

            Assert.IsFalse(machine.TryTransition((B9NavigationState)42));
            Assert.AreEqual(B9NavigationState.OutdoorGps, machine.Current);
        }

        [Test]
        public void FullHandoverCycle_EntersAndLeavesTheBuilding()
        {
            var machine = new B9NavigationStateMachine();

            Assert.IsTrue(machine.TryTransition(B9NavigationState.EnteringWithPdr));
            Assert.IsTrue(machine.TryTransition(B9NavigationState.VpsScanning));
            Assert.IsTrue(machine.TryTransition(B9NavigationState.VpsFailed));
            Assert.IsTrue(machine.TryTransition(B9NavigationState.VpsScanning), "retry after a failed scan");
            Assert.IsTrue(machine.TryTransition(B9NavigationState.IndoorVps));
            Assert.IsFalse(machine.TryTransition(B9NavigationState.OutdoorGps), "indoors never jumps straight to GPS");
            Assert.IsTrue(machine.TryTransition(B9NavigationState.ExitingWithPdr));
            Assert.IsTrue(machine.TryTransition(B9NavigationState.OutdoorGps));
        }

        [Test]
        public void ReliabilityTransition_KeepsItsValuesAndReplacesANullReason()
        {
            var transition = new B9ReliabilityTransition(
                B9NavigationState.VpsScanning,
                B9NavigationState.IndoorVps,
                B9PoseSource.Vps,
                null,
                12.5f);

            Assert.AreEqual(B9NavigationState.VpsScanning, transition.Previous);
            Assert.AreEqual(B9NavigationState.IndoorVps, transition.Current);
            Assert.AreEqual(B9PoseSource.Vps, transition.Source);
            Assert.AreEqual(string.Empty, transition.Reason);
            Assert.AreEqual(12.5f, transition.Timestamp);
            Assert.AreEqual("why", new B9ReliabilityTransition(
                B9NavigationState.OutdoorGps, B9NavigationState.EnteringWithPdr, B9PoseSource.Pdr, "why", 0f).Reason);
        }

        [TestCase(5.9f, 10f, false, TestName = "ShouldRetreatFromEntry_NotFarEnough_Stays")]
        [TestCase(6f, 2.9f, false, TestName = "ShouldRetreatFromEntry_NotLongEnough_Stays")]
        [TestCase(6f, 3f, true, TestName = "ShouldRetreatFromEntry_FarAndLongEnough_Retreats")]
        public void ShouldRetreatFromEntry(float distance, float seconds, bool expected)
        {
            Assert.AreEqual(expected, B9ReliableNavigationController.ShouldRetreatFromEntry(distance, seconds, 6f, 3f));
        }

        private static B9NavigationStateMachine MachineIn(B9NavigationState state)
        {
            var machine = new B9NavigationStateMachine();
            B9NavigationState[] path = state switch
            {
                B9NavigationState.OutdoorGps => Array.Empty<B9NavigationState>(),
                B9NavigationState.EnteringWithPdr => new[] { B9NavigationState.EnteringWithPdr },
                B9NavigationState.VpsScanning => new[]
                    { B9NavigationState.EnteringWithPdr, B9NavigationState.VpsScanning },
                B9NavigationState.VpsFailed => new[]
                    { B9NavigationState.EnteringWithPdr, B9NavigationState.VpsScanning, B9NavigationState.VpsFailed },
                B9NavigationState.IndoorVps => new[]
                    { B9NavigationState.EnteringWithPdr, B9NavigationState.VpsScanning, B9NavigationState.IndoorVps },
                _ => new[]
                {
                    B9NavigationState.EnteringWithPdr, B9NavigationState.VpsScanning,
                    B9NavigationState.IndoorVps, B9NavigationState.ExitingWithPdr,
                },
            };
            foreach (B9NavigationState step in path)
                Assert.IsTrue(machine.TryTransition(step));
            Assert.AreEqual(state, machine.Current);
            return machine;
        }
    }
}
