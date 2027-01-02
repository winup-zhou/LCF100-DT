using System;
using System.Collections.Generic;
using System.Globalization;

using Lcf100Dt.Map;

namespace Lcf100Dt.Tests
{
    internal static class Program
    {
        private static int passed;
        private static int failed;

        private static int Main()
        {
            Run("Speed code indices 9..18 follow the requested table", TestSpeedCodeTable);
            Run("Mode keyboard rotation clamps and defaults to 0", TestModeRotation);
            Run("Mode switch outputs exactly the four integers 0..3", TestModePositionIntegers);
            Run("Station-jump reset returns mode switch to 0 and clears protection", TestStationJumpReset);
            Run("Running / zero-target / target speed outputs", TestModeOutputs);
            Run("ATP code valid lamp blinks only outside CM", TestCodeValidLamp);
            Run("Overspeed warning thresholds and hysteresis", TestOverspeed);
            Run("Maximum safe speed protection: traction cut, service brake, emergency brake", TestMaximumSafeSpeedProtection);
            Run("Buzzer: 2s cycle, brake cuts sound but keeps alarm lamp", TestBuzzer);
            Run("ATP fault self-test and simulated fault", TestAtpFault);
            Run("Self-test inhibits ATP outputs and code-valid lamp in any mode", TestSelfTestInhibit);
            Run("Traction cut: neutral and ATP self-test, released in EUM/RM/CM", TestTractionPolicy);
            Run("Cab interlock: key position, reverser brake and off-brake form", TestCabInterlock);
            Run("PSD open/close delay and communication state", TestPsdSimulator);
            Run("PSD start delay + movement duration, IsMoving and TargetOpen", TestPsdMovingAndDurations);
            Run("PSD communication runs through car-door closing only", TestPsdCommunicationWindow);
            Run("PSD fault and stop-aligned window checks", TestPsdFaultAndWindow);
            Run("Stop aligned is independent of platform doors", TestStopAlignmentWithoutPlatformDoors);
            Run("PSD linkage requires stop alignment (no action when not aligned)", TestPsdLinkRequiresStopAlignment);
            Run("Onboard mask invalidates wayside PSD linkage (PSD idle while masked)", TestPsdMaskInvalidatesWaysideLink);
            Run("Door control policy: key, door enable, bypass and speed", TestDoorControlPolicy);
            Run("Door enable is zero speed only; PSD lamps need platform doors", TestDoorEnableAndPsdLamps);
            Run("PSD communication blinks only while opening/closing", TestPsdCommunicationBlink);
            Run("Door state reader: open target vs closing from BVE raw fields", TestDoorStateReader);
            Run("PSD external control: delay override, closing flag and release", TestPsdExternalControl);
            Run("Output mask interface: enable/disable, set and reset", TestOutputMaskInterface);
            Run("Onboard mask: inputs treated as cab inactive and handles N+EB", TestOnboardInputMask);

            Console.WriteLine();
            Console.WriteLine($"Tests passed: {passed}, failed: {failed}");
            return failed == 0 ? 0 : 1;
        }

        private static void TestSpeedCodeTable()
        {
            string[] expected =
            {
                "0/0", "20/0", "28/19", "28/27", "38/27",
                "38/37", "59/37", "59/58", "74/58", "74/73",
            };
            for (int i = 0; i < expected.Length; i++)
            {
                True(LcfSpeedCodes.TryByIndex(9 + i, out LcfSpeedCode code), $"index {9 + i} valid");
                Equal(expected[i], code.Label, $"index {9 + i} label");
                Equal(9 + i, code.Index, $"index {9 + i} index");
            }
            for (int i = 0; i <= 8; i++)
                False(LcfSpeedCodes.TryByIndex(i, out _), $"index {i} must be invalid");
            False(LcfSpeedCodes.TryByIndex(19, out _), "index 19 invalid");
            Equal(9, LcfSpeedCodes.Stop.Index, "stop code index");
            Equal(0, LcfSpeedCodes.Stop.TargetSpeedKmh, "stop target");
        }

        private static void TestModeRotation()
        {
            LcfOnboardModel model = new LcfOnboardModel();
            Equal(LcfMode.Neutral, model.Mode, "default mode is 0");
            Equal(1, (int)model.Mode, "0 position value");
            True(model.RotateMode(+1), "cw to RM");
            Equal(LcfMode.RM, model.Mode, "RM");
            True(model.RotateMode(+1), "cw to CM");
            Equal(LcfMode.CM, model.Mode, "CM");
            False(model.RotateMode(+1), "CW stop at CM");
            Equal(LcfMode.CM, model.Mode, "still CM");
            True(model.RotateMode(-1), "ccw to RM");
            True(model.RotateMode(-1), "ccw to 0");
            True(model.RotateMode(-1), "ccw to EUM");
            False(model.RotateMode(-1), "CCW stop at EUM");
            Equal(LcfMode.EUM, model.Mode, "EUM");
        }

        private static void TestModeOutputs()
        {
            LcfOnboardModel model = new LcfOnboardModel();
            LcfSpeedCodes.TryByIndex(18, out LcfSpeedCode code18);
            LcfSpeedCodes.TryByIndex(9, out LcfSpeedCode code9);

            // 0 position: no target, no running, no zero-target.
            LcfOnboardOutputs o = model.Update(0, code18, 10, false, -1, false, false, false, false);
            False(o.Running, "0 position running off");
            False(o.ZeroTargetSpeed, "0 position zero-target off");
            Equal(0, o.TargetSpeedDeciKmh, "0 position target zero");
            Equal(0, o.ActualSpeedDeciKmh, "0 position speedometer inactive even when moving");

            // CM 74/73.
            model.RotateMode(+1);
            model.RotateMode(+1);
            o = model.Update(0, code18, 49.0, false, -1, false, false, false, false);
            Equal(730, o.TargetSpeedDeciKmh, "CM target 73 * 10");
            True(o.Running, "CM target nonzero running on");
            False(o.ZeroTargetSpeed, "CM nonzero zero-target off");
            Equal(490, o.ActualSpeedDeciKmh, "actual 49 * 10");

            // CM 0/0.
            o = model.Update(1000, code9, 0.0, false, -1, false, false, false, false);
            Equal(0, o.TargetSpeedDeciKmh, "CM 0/0 target zero");
            False(o.Running, "CM 0/0 running off");
            True(o.ZeroTargetSpeed, "CM 0/0 zero-target on");

            // RM forward / reverse target speeds.
            model.Reset();
            model.RotateMode(+1);
            o = model.Update(0, code18, 0.0, false, -1, false, false, false, false);
            Equal(250, o.TargetSpeedDeciKmh, "RM forward target 25");
            False(o.Running, "RM forward running lamp off");
            False(o.ZeroTargetSpeed, "RM zero-target off");
            o = model.Update(0, code18, 0.0, true, -1, false, false, false, false);
            Equal(200, o.TargetSpeedDeciKmh, "RM reverse target 20");
            o = model.Update(0, code18, 30.0, false, -1, false, false, false, false);
            Equal(300, o.ActualSpeedDeciKmh, "RM actual speed 30 * 10");

            // EUM: no target / zero target / running.
            model.Reset();
            model.RotateMode(-1);
            o = model.Update(0, code18, 50.0, false, -1, false, false, false, false);
            Equal(0, o.TargetSpeedDeciKmh, "EUM target zero");
            False(o.Running, "EUM running off");
            False(o.ZeroTargetSpeed, "EUM zero-target off");
        }

        private static void TestStationJumpReset()
        {
            LcfOnboardModel model = new LcfOnboardModel();
            LcfSpeedCodes.TryByIndex(18, out LcfSpeedCode code18);
            model.RotateMode(+1);
            model.RotateMode(+1); // CM
            LcfOnboardOutputs before = model.Update(0, code18, 74.0, false, -1, false, false, false, false);
            Equal(3, before.ModePosition, "CM before jump");
            True(before.EmergencyBrakeActive, "EB active before jump");

            // Station jump handling calls Reset(): mode switch back to 0, protection cleared.
            model.Reset();
            LcfOnboardOutputs after = model.Update(100, code18, 74.0, false, -1, false, false, false, false);
            Equal(1, after.ModePosition, "station jump reset returns mode switch to 0 position");
            Equal(0, after.TargetSpeedDeciKmh, "0 position target 0 after jump");
            Equal(0, after.ActualSpeedDeciKmh, "0 position actual needle 0 after jump");
            False(after.Running, "running lamp off after jump");
            False(after.OverspeedAlarm, "overspeed alarm cleared after jump");
            False(after.ServiceBrakeActive, "service brake cleared after jump");
            False(after.EmergencyBrakeActive, "EB cleared after jump");
            True(after.TractionCut, "0 position cuts traction after jump");
        }

        private static void TestModePositionIntegers()
        {
            LcfOnboardModel model = new LcfOnboardModel();
            LcfSpeedCode none = LcfSpeedCode.None;

            LcfOnboardOutputs o = model.Update(0, none, 0.0, false, -1, false, false, false, false);
            Equal(1, o.ModePosition, "Neutral outputs integer 1");
            True(model.RotateMode(-1), "ccw to EUM");
            o = model.Update(100, none, 0.0, false, -1, false, false, false, false);
            Equal(0, o.ModePosition, "EUM outputs integer 0");
            True(model.RotateMode(+1), "cw to Neutral");
            o = model.Update(200, none, 0.0, false, -1, false, false, false, false);
            Equal(1, o.ModePosition, "0 position outputs integer 1");
            True(model.RotateMode(+1), "cw to RM");
            o = model.Update(300, none, 0.0, false, -1, false, false, false, false);
            Equal(2, o.ModePosition, "RM outputs integer 2");
            True(model.RotateMode(+1), "cw to CM");
            o = model.Update(400, none, 0.0, false, -1, false, false, false, false);
            Equal(3, o.ModePosition, "CM outputs integer 3");

            // Clamped ends never emit a fifth value or intermediate position.
            False(model.RotateMode(+1), "CW stop at CM");
            o = model.Update(500, none, 0.0, false, -1, false, false, false, false);
            Equal(3, o.ModePosition, "still CM integer 3");
            model.Reset();
            for (int i = 0; i < 4; i++)
            {
                o = model.Update(600 + i * 100, none, 0.0, false, -1, false, false, false, false);
                True(o.ModePosition >= 0 && o.ModePosition <= 3, "mode position stays within 0..3");
                model.RotateMode(+1);
            }
        }

        private static void TestCodeValidLamp()
        {
            LcfOnboardModel model = new LcfOnboardModel();
            LcfSpeedCodes.TryByIndex(18, out LcfSpeedCode code18);
            const double zero = 0.0;
            // 0 position: valid code blinks with 500ms period (250ms on/off).
            LcfOnboardOutputs o = model.Update(0, code18, zero, false, -1, false, false, false, false);
            True(o.CodeValidLamp, "code valid on at phase 0");
            o = model.Update(249, code18, zero, false, -1, false, false, false, false);
            True(o.CodeValidLamp, "code valid on at phase 249");
            o = model.Update(250, code18, zero, false, -1, false, false, false, false);
            False(o.CodeValidLamp, "code valid off at phase 250");
            o = model.Update(500, code18, zero, false, -1, false, false, false, false);
            True(o.CodeValidLamp, "code valid on again at 500");

            // RM still blinks when valid.
            model.Reset();
            model.RotateMode(+1);
            o = model.Update(0, code18, zero, false, -1, false, false, false, false);
            True(o.CodeValidLamp, "code valid blinks in RM");

            // CM suppresses code-valid lamp.
            model.Reset();
            model.RotateMode(+1);
            model.RotateMode(+1);
            o = model.Update(0, code18, zero, false, -1, false, false, false, false);
            False(o.CodeValidLamp, "code valid off in CM");

            // No valid code.
            model.Reset();
            LcfSpeedCode none = LcfSpeedCode.None;
            o = model.Update(0, none, zero, false, -1, false, false, false, false);
            False(o.HasValidCode, "no code invalid");
            False(o.CodeValidLamp, "no code lamp off");
        }

        private static void TestOverspeed()
        {
            LcfOnboardModel model = new LcfOnboardModel();
            LcfSpeedCodes.TryByIndex(18, out LcfSpeedCode code18); // 74/73
            model.RotateMode(+1);
            model.RotateMode(+1); // CM

            // Target 73: on when within 3 km/h (speed > 70); off at 6 km/h below target (<= 67).
            LcfOnboardOutputs o = model.Update(0, code18, 69.5, false, -1, false, false, false, false);
            False(o.OverspeedAlarm, "69.5 not warning");
            o = model.Update(100, code18, 70.0, false, -1, false, false, false, false);
            False(o.OverspeedAlarm, "70.0 not warning (不足3)");
            o = model.Update(200, code18, 70.5, false, -1, false, false, false, false);
            True(o.OverspeedAlarm, "70.5 warning");
            o = model.Update(300, code18, 69.5, false, -1, false, false, false, false);
            True(o.OverspeedAlarm, "69.5 still warning with 6 km/h release margin");
            o = model.Update(400, code18, 68.0, false, -1, false, false, false, false);
            True(o.OverspeedAlarm, "68.0 still warning");
            o = model.Update(500, code18, 67.0, false, -1, false, false, false, false);
            False(o.OverspeedAlarm, "67.0 clears (6 km/h below target)");

            // Hysteresis version: alarm at 70.5, release only at <= 67 for target 73.
            LcfOnboardSettings settings = new LcfOnboardSettings
            {
                OverspeedWarningMarginKmh = 3.0,
                OverspeedReleaseMarginKmh = 6.0,
            };
            LcfOnboardModel hysteretic = new LcfOnboardModel(settings);
            hysteretic.RotateMode(+1);
            hysteretic.RotateMode(+1);
            o = hysteretic.Update(0, code18, 70.5, false, -1, false, false, false, false);
            True(o.OverspeedAlarm, "hysteresis: 70.5 warning");
            o = hysteretic.Update(100, code18, 68.0, false, -1, false, false, false, false);
            True(o.OverspeedAlarm, "hysteresis: 68 still warning");
            o = hysteretic.Update(200, code18, 67.0, false, -1, false, false, false, false);
            False(o.OverspeedAlarm, "hysteresis: 67 clears");

            // Target 0: moving warns, standstill clears.
            LcfSpeedCodes.TryByIndex(9, out LcfSpeedCode code9);
            model.Reset();
            model.RotateMode(+1);
            model.RotateMode(+1);
            o = model.Update(0, code9, 0.0, false, -1, false, false, false, false);
            False(o.OverspeedAlarm, "target 0 at standstill no warning");
            o = model.Update(100, code9, 1.0, false, -1, false, false, false, false);
            True(o.OverspeedAlarm, "target 0 moving warning");
            o = model.Update(200, code9, 0.0, false, -1, false, false, false, false);
            False(o.OverspeedAlarm, "target 0 stops warning clears");

            // EUM has no warning.
            model.Reset();
            model.RotateMode(-1);
            o = model.Update(0, code18, 100.0, false, -1, false, false, false, false);
            False(o.OverspeedAlarm, "EUM no overspeed warning");
        }

        private static void TestMaximumSafeSpeedProtection()
        {
            LcfSpeedCodes.TryByIndex(18, out LcfSpeedCode code74_73);
            LcfSpeedCodes.TryByIndex(17, out LcfSpeedCode code74_58);
            LcfSpeedCodes.TryByIndex(10, out LcfSpeedCode code20_0);
            LcfSpeedCodes.TryByIndex(9, out LcfSpeedCode code0_0);

            // CM 74/73: target 73 (alarm/cut traction), MSS 74 (service at >72, EB at >=74).
            LcfOnboardModel model = new LcfOnboardModel();
            model.RotateMode(+1);
            model.RotateMode(+1);
            LcfOnboardOutputs o = model.Update(0, code74_73, 0.0, false, -1, false, false, false, false);
            Equal(74.0, o.MaxSafeSpeedKmh, "74/73 max safe speed 74");
            Equal(72.0, o.ServiceBrakeOnThresholdKmh, "service brake on at MSS-2");
            Equal(71.0, o.ServiceBrakeOffThresholdKmh, "service brake off at MSS-3");
            Equal(74.0, o.EmergencyBrakeThresholdKmh, "EB threshold is MSS");
            False(o.TractionCut, "no traction cut at standstill");
            False(o.ServiceBrakeActive, "no service brake at standstill");
            False(o.EmergencyBrakeActive, "no EB at standstill");

            o = model.Update(100, code74_73, 70.5, false, -1, false, false, false, false);
            True(o.OverspeedAlarm, "70.5: overspeed alarm");
            True(o.OverspeedBuzzer, "70.5: buzzer on");
            True(o.TractionCut, "70.5: overspeed cuts traction");
            False(o.ServiceBrakeActive, "70.5: below service brake threshold 72");
            False(o.EmergencyBrakeActive, "70.5: below EB threshold 74");

            o = model.Update(200, code74_73, 71.5, false, -1, false, false, false, false);
            True(o.OverspeedAlarm, "71.5: alarm");
            False(o.ServiceBrakeActive, "71.5: still below service brake threshold 72");
            False(o.EmergencyBrakeActive, "71.5: no EB");
            True(o.TractionCut, "71.5: traction cut by alarm");

            o = model.Update(300, code74_73, 72.1, false, -1, false, false, false, false);
            True(o.OverspeedAlarm, "72.1: alarm");
            True(o.ServiceBrakeActive, "72.1: max service brake applied");
            False(o.EmergencyBrakeActive, "72.1: no EB yet");
            True(o.TractionCut, "72.1: traction cut");

            o = model.Update(400, code74_73, 73.0, false, -1, false, false, false, false);
            True(o.ServiceBrakeActive, "73.0: service brake remains on");
            False(o.EmergencyBrakeActive, "73.0: no EB below MSS 74");

            o = model.Update(500, code74_73, 74.0, false, -1, false, false, false, false);
            True(o.EmergencyBrakeActive, "74.0: emergency brake at MSS");
            True(o.ServiceBrakeActive, "74.0: service brake also active");
            True(o.TractionCut, "74.0: traction cut");

            // EB stays latched while decelerating until the train stops.
            o = model.Update(600, code74_73, 71.0, false, -1, false, false, false, false);
            True(o.EmergencyBrakeActive, "71.0 in EB: EB stays latched");
            False(o.ServiceBrakeActive, "71.0: service brake released at MSS-3");
            True(o.OverspeedAlarm, "71.0: alarm still on");
            True(o.TractionCut, "71.0: traction still cut by EB");
            o = model.Update(700, code74_73, 68.0, false, -1, false, false, false, false);
            True(o.EmergencyBrakeActive, "68.0 in EB: EB stays latched");
            True(o.OverspeedAlarm, "68.0: alarm still on");
            o = model.Update(800, code74_73, 67.0, false, -1, false, false, false, false);
            True(o.EmergencyBrakeActive, "67.0 in EB: EB stays latched");
            False(o.OverspeedAlarm, "67.0: alarm cleared at target-6");
            True(o.TractionCut, "67.0: traction still cut by EB");
            o = model.Update(900, code74_73, 10.0, false, -1, false, false, false, false);
            True(o.EmergencyBrakeActive, "10.0 in EB: EB stays latched until stop");
            o = model.Update(1000, code74_73, 0.0, false, -1, false, false, false, false,
                driverPowerNotch: 5);
            False(o.EmergencyBrakeActive, "0.0: EB releases as soon as the train has stopped");
            False(o.ServiceBrakeActive, "0.0: service brake off");
            False(o.OverspeedAlarm, "0.0: alarm off");
            False(o.TractionCutRaw, "0.0: traction cut cause gone");
            True(o.TractionCut, "0.0 with driver power still in traction: traction cut latched");
            o = model.Update(1050, code74_73, 0.0, false, -1, false, false, false, false,
                driverPowerNotch: 3);
            True(o.TractionCut, "handle still in traction: traction stays cut");
            o = model.Update(1100, code74_73, 0.0, false, -1, false, false, false, false,
                driverPowerNotch: 0);
            False(o.TractionCut, "handle returned to 0: traction cut released");
            o = model.Update(1200, code74_73, 0.0, false, -1, false, false, false, false,
                driverPowerNotch: 3);
            False(o.TractionCut, "after release, normal traction is allowed below limits");

            // CM 74/58: at 70 km/h only overspeed alarm/traction cut (target 58);
            // service brake is tied to the current section MSS 74, not the next target 58.
            model = new LcfOnboardModel();
            model.RotateMode(+1);
            model.RotateMode(+1);
            o = model.Update(0, code74_58, 70.0, false, -1, false, false, false, false);
            True(o.OverspeedAlarm, "74/58 at 70: alarm (target 58)");
            True(o.TractionCut, "74/58 at 70: traction cut");
            False(o.ServiceBrakeActive, "74/58 at 70: below MSS-2 (72)");
            False(o.EmergencyBrakeActive, "74/58 at 70: below MSS 74");
            o = model.Update(100, code74_58, 72.1, false, -1, false, false, false, false);
            True(o.ServiceBrakeActive, "74/58 at 72.1: service brake");
            False(o.EmergencyBrakeActive, "74/58 at 72.1: no EB");
            o = model.Update(200, code74_58, 74.0, false, -1, false, false, false, false);
            True(o.EmergencyBrakeActive, "74/58 at 74.0: EB at MSS");

            // RM: 25 km/h limit is protected as MSS (service >23, EB >=25); traction cut at alarm >22.
            model = new LcfOnboardModel();
            model.RotateMode(+1);
            o = model.Update(0, code74_73, 22.1, false, -1, false, false, false, false);
            True(o.OverspeedAlarm, "RM 22.1: alarm");
            True(o.TractionCut, "RM 22.1: traction cut");
            False(o.ServiceBrakeActive, "RM 22.1: below 23");
            False(o.EmergencyBrakeActive, "RM 22.1: below 25");
            o = model.Update(100, code74_73, 23.1, false, -1, false, false, false, false);
            True(o.ServiceBrakeActive, "RM 23.1: service brake");
            False(o.EmergencyBrakeActive, "RM 23.1: no EB");
            o = model.Update(200, code74_73, 25.0, false, -1, false, false, false, false);
            True(o.EmergencyBrakeActive, "RM 25.0: EB");
            o = model.Update(300, code74_73, 0.0, false, -1, false, false, false, false);
            False(o.EmergencyBrakeActive, "RM 0.0: EB releases after stop");
            False(o.ServiceBrakeActive, "RM 0.0: service brake off");

            // RM reverse: manual limit 20 km/h (forward is 25): alarm >17, service >18, EB >=20.
            o = model.Update(500, code74_73, 0.0, true, -1, false, false, false, false);
            Equal(200, o.TargetSpeedDeciKmh, "RM reverse target 20");
            Equal(20.0, o.MaxSafeSpeedKmh, "RM reverse max safe speed 20");
            Equal(18.0, o.ServiceBrakeOnThresholdKmh, "RM reverse service brake on at 18");
            Equal(17.0, o.ServiceBrakeOffThresholdKmh, "RM reverse service brake off at 17");
            Equal(20.0, o.EmergencyBrakeThresholdKmh, "RM reverse EB at 20");
            o = model.Update(600, code74_73, 17.1, true, -1, false, false, false, false);
            True(o.OverspeedAlarm, "RM reverse 17.1: alarm");
            True(o.TractionCut, "RM reverse 17.1: traction cut");
            False(o.ServiceBrakeActive, "RM reverse 17.1: below 18");
            False(o.EmergencyBrakeActive, "RM reverse 17.1: below 20");
            o = model.Update(700, code74_73, 18.1, true, -1, false, false, false, false);
            True(o.ServiceBrakeActive, "RM reverse 18.1: service brake");
            False(o.EmergencyBrakeActive, "RM reverse 18.1: no EB");
            o = model.Update(800, code74_73, 20.0, true, -1, false, false, false, false);
            True(o.EmergencyBrakeActive, "RM reverse 20.0: EB");
            o = model.Update(900, code74_73, 0.0, true, -1, false, false, false, false);
            False(o.EmergencyBrakeActive, "RM reverse 0.0: EB releases after stop");

            // CM 20/0: target 0 (alarm at any movement), MSS 20 (service >18, EB >=20).
            model = new LcfOnboardModel();
            model.RotateMode(+1);
            model.RotateMode(+1);
            o = model.Update(0, code20_0, 15.0, false, -1, false, false, false, false);
            True(o.OverspeedAlarm, "20/0 at 15: alarm");
            True(o.TractionCut, "20/0 at 15: traction cut");
            False(o.ServiceBrakeActive, "20/0 at 15: below 18");
            False(o.EmergencyBrakeActive, "20/0 at 15: below 20");
            o = model.Update(100, code20_0, 19.0, false, -1, false, false, false, false);
            True(o.ServiceBrakeActive, "20/0 at 19: service brake");
            False(o.EmergencyBrakeActive, "20/0 at 19: no EB");
            o = model.Update(200, code20_0, 20.0, false, -1, false, false, false, false);
            True(o.EmergencyBrakeActive, "20/0 at 20: EB");
            o = model.Update(300, code20_0, 0.0, false, -1, false, false, false, false);
            False(o.EmergencyBrakeActive, "20/0 at 0: EB clears");

            // CM 0/0: any movement triggers EB; standstill is clear.
            model = new LcfOnboardModel();
            model.RotateMode(+1);
            model.RotateMode(+1);
            o = model.Update(0, code0_0, 0.0, false, -1, false, false, false, false);
            False(o.TractionCut, "0/0 at 0: no traction cut");
            False(o.EmergencyBrakeActive, "0/0 at 0: no EB");
            o = model.Update(100, code0_0, 0.5, false, -1, false, false, false, false);
            True(o.OverspeedAlarm, "0/0 at 0.5: alarm");
            True(o.TractionCut, "0/0 at 0.5: traction cut");
            True(o.EmergencyBrakeActive, "0/0 at 0.5: EB");
            o = model.Update(200, code0_0, 0.0, false, -1, false, false, false, false);
            False(o.EmergencyBrakeActive, "0/0 at 0: EB clears");
            False(o.OverspeedAlarm, "0/0 at 0: alarm clears");
            False(o.TractionCut, "0/0 at 0: traction restored");

            // EUM: no monitoring / protection / traction cut.
            model = new LcfOnboardModel();
            model.RotateMode(-1);
            o = model.Update(0, code74_73, 80.0, false, -1, false, false, false, false);
            False(o.OverspeedAlarm, "EUM 80: no alarm");
            False(o.TractionCut, "EUM 80: no traction cut");
            False(o.ServiceBrakeActive, "EUM 80: no service brake");
            False(o.EmergencyBrakeActive, "EUM 80: no EB");

            // ATP self-test: protection inhibited; traction cut only.
            model = new LcfOnboardModel();
            model.RotateMode(+1);
            model.RotateMode(+1);
            o = model.Update(1000, code74_73, 80.0, false, 1000.0, false, false, false, false);
            True(o.SelfTestActive, "self-test active");
            True(o.TractionCut, "self-test cuts traction");
            False(o.OverspeedAlarm, "self-test: no alarm");
            False(o.ServiceBrakeActive, "self-test: no service brake");
            False(o.EmergencyBrakeActive, "self-test: no EB");

            // 0 position cut -> switch to RM while the driver still holds traction:
            // traction remains cut until the power handle returns to 0 (leaves traction).
            model = new LcfOnboardModel();
            o = model.Update(0, code74_73, 0.0, false, -1, false, false, false, false,
                driverPowerNotch: 5);
            True(o.TractionCut, "0 position: traction cut");
            True(model.RotateMode(+1), "0 -> RM");
            o = model.Update(100, code74_73, 0.0, false, -1, false, false, false, false,
                driverPowerNotch: 5);
            False(o.TractionCutRaw, "RM: raw cut condition gone");
            True(o.TractionCut, "RM with handle still in traction: cut stays latched");
            o = model.Update(200, code74_73, 0.0, false, -1, false, false, false, false,
                driverPowerNotch: 0);
            False(o.TractionCut, "RM handle returned to 0: traction restored");
        }

        private static void TestBuzzer()
        {
            LcfOnboardModel model = new LcfOnboardModel();
            Equal(2000.0, model.Settings.BuzzerPeriodMs, "buzzer period is 2s");
            LcfSpeedCodes.TryByIndex(18, out LcfSpeedCode code18);
            model.RotateMode(+1);
            model.RotateMode(+1);

            // Warning starts at t=1000. 2s cycle: on for 1000ms, silent for 1000ms.
            LcfOnboardOutputs o = model.Update(1000, code18, 70.5, false, -1, false, false, false, false);
            True(o.OverspeedAlarm, "warning active");
            True(o.OverspeedBuzzer, "buzzer on at start");
            True(o.BuzzerSoundActive, "sound active");
            o = model.Update(1499, code18, 70.5, false, -1, false, false, false, false);
            True(o.OverspeedBuzzer, "buzzer on at 499ms");
            o = model.Update(1999, code18, 70.5, false, -1, false, false, false, false);
            True(o.OverspeedBuzzer, "buzzer on until 999ms");
            o = model.Update(2000, code18, 70.5, false, -1, false, false, false, false);
            False(o.OverspeedBuzzer, "buzzer lamp off at 1000ms");
            True(o.OverspeedAlarm, "alarm lamp stays on during silent half");
            True(o.BuzzerSoundActive, "2s WAV loop keeps running during silent half");
            o = model.Update(2999, code18, 70.5, false, -1, false, false, false, false);
            False(o.OverspeedBuzzer, "buzzer off until 1999ms");
            o = model.Update(3000, code18, 70.5, false, -1, false, false, false, false);
            True(o.OverspeedBuzzer, "buzzer on again at 2000ms");

            // Apply brake: buzzer/sound cut, alarm lamp stays on (Batong Line rule).
            o = model.Update(3100, code18, 70.5, false, -1, false, false, false, false, brakeApplied: true);
            True(o.OverspeedAlarm, "brake: alarm lamp remains");
            False(o.OverspeedBuzzer, "brake: buzzer lamp off");
            False(o.BuzzerSoundActive, "brake: sound stopped");
            o = model.Update(3400, code18, 70.5, false, -1, false, false, false, false, brakeApplied: true);
            False(o.OverspeedBuzzer, "brake: still silent");
            False(o.BuzzerSoundActive, "brake: sound still stopped");

            // Release brake while still overspeed: cycle restarts and sound resumes.
            o = model.Update(3500, code18, 71.0, false, -1, false, false, false, false, brakeApplied: false);
            True(o.OverspeedAlarm, "release: alarm still active");
            True(o.OverspeedBuzzer, "release: buzzer restarts on");
            True(o.BuzzerSoundActive, "release: sound resumes");
            o = model.Update(4499, code18, 71.0, false, -1, false, false, false, false, brakeApplied: false);
            True(o.OverspeedBuzzer, "release: on for 999ms");
            o = model.Update(4500, code18, 71.0, false, -1, false, false, false, false, brakeApplied: false);
            False(o.OverspeedBuzzer, "release: silent at 1000ms");

            // Slow below release threshold: warning and sound clear.
            o = model.Update(4600, code18, 60.0, false, -1, false, false, false, false, brakeApplied: false);
            False(o.OverspeedAlarm, "warning cleared");
            False(o.BuzzerSoundActive, "sound stopped");
            False(o.OverspeedBuzzer, "buzzer lamp off");
        }

        private static void TestAtpFault()
        {
            LcfOnboardModel model = new LcfOnboardModel(new LcfOnboardSettings { SelfTestSeconds = 20.0 });
            LcfSpeedCode code = LcfSpeedCode.None;
            LcfOnboardOutputs o = model.Update(0, code, 0, false, 0.0, false, false, false, false);
            True(o.AtpFault, "self-test lamp on at elapsed 0");
            o = model.Update(250, code, 0, false, 250.0, false, false, false, false);
            False(o.AtpFault, "self-test lamp off at 250ms");
            o = model.Update(500, code, 0, false, 500.0, false, false, false, false);
            True(o.AtpFault, "self-test lamp on at 500ms");
            o = model.Update(20000, code, 0, false, 20000.0, false, false, false, false);
            False(o.AtpFault, "self-test ends at 20s");

            LcfOnboardModel fault = new LcfOnboardModel(new LcfOnboardSettings { SimulateAtpFault = true });
            o = fault.Update(30000, code, 0, false, 30000.0, false, false, false, false);
            True(o.AtpFault, "simulated fault steady");
            LcfOnboardModel disabled = new LcfOnboardModel(new LcfOnboardSettings { SelfTestSeconds = 0, SimulateAtpFault = false });
            o = disabled.Update(0, code, 0, false, 0.0, false, false, false, false);
            False(o.AtpFault, "self-test disabled");
        }

        private static void TestSelfTestInhibit()
        {
            LcfOnboardModel model = new LcfOnboardModel(); // default 20s self-test
            LcfSpeedCodes.TryByIndex(18, out LcfSpeedCode code18); // 74/73

            // Not ready before self-test (cab inactive / reverser not forward):
            // outputs inhibited, fault lamp off, traction cut; not "self-test active".
            LcfOnboardModel pre = new LcfOnboardModel();
            pre.RotateMode(+1);
            pre.RotateMode(+1); // CM
            LcfOnboardOutputs p = pre.Update(
                0, code18, 50.0, false, -1,
                false, false, false, false,
                atpInhibited: true);
            True(p.AtpInhibited, "not ready: ATP inhibited");
            False(p.SelfTestActive, "not ready: self-test not running yet");
            False(p.AtpFault, "not ready: fault lamp off");
            False(p.CodeValidLamp, "not ready: code-valid lamp off");
            False(p.OverspeedAlarm, "not ready: no overspeed alarm");
            False(p.Running, "not ready: running lamp off");
            Equal(0, p.TargetSpeedDeciKmh, "not ready: target 0");
            Equal(0, p.ActualSpeedDeciKmh, "not ready: actual speed needle 0");
            True(p.TractionCut, "not ready: traction cut");
            False(p.ServiceBrakeActive, "not ready: no service brake");
            False(p.EmergencyBrakeActive, "not ready: no EB");

            // 0 position during self-test: code-valid lamp must stay off and nothing runs.
            LcfOnboardOutputs o = model.Update(1000, code18, 0.0, false, 1000.0, false, false, false, false);
            True(o.SelfTestActive, "self-test active");
            True(o.AtpFault, "fault lamp blinks during self-test at phase 0");
            False(o.CodeValidLamp, "code-valid lamp off during self-test at 0 position");
            False(o.Running, "running off during self-test");
            Equal(0, o.TargetSpeedDeciKmh, "target 0 during self-test");
            Equal(0, o.ActualSpeedDeciKmh, "actual speed needle 0 during self-test");

            // Rotate to RM during self-test: mode knob moves but ATP does not operate.
            True(model.RotateMode(+1), "can rotate to RM during self-test");
            o = model.Update(1500, code18, 50.0, false, 1500.0, false, false, false, false);
            Equal(2, o.ModePosition, "mode needle reports RM position");
            True(o.SelfTestActive, "still in self-test");
            Equal(0, o.TargetSpeedDeciKmh, "RM target suppressed during self-test");
            False(o.Running, "RM running lamp off during self-test");
            False(o.CodeValidLamp, "code-valid lamp off in RM during self-test");
            False(o.OverspeedAlarm, "no overspeed alarm during self-test");
            False(o.OverspeedBuzzer, "no buzzer during self-test");
            False(o.BuzzerSoundActive, "no sound during self-test");
            Equal(0, o.ActualSpeedDeciKmh, "actual speed needle suppressed during self-test");

            // Rotate to CM during self-test: no target, no zero-target lamp, no code-valid blink.
            True(model.RotateMode(+1), "can rotate to CM during self-test");
            o = model.Update(3000, code18, 80.0, false, 3000.0, false, false, false, false);
            Equal(3, o.ModePosition, "mode needle reports CM position");
            Equal(0, o.TargetSpeedDeciKmh, "CM target suppressed during self-test");
            False(o.Running, "CM running lamp off during self-test");
            False(o.ZeroTargetSpeed, "CM zero-target lamp off during self-test");
            False(o.OverspeedAlarm, "CM overspeed suppressed during self-test");
            False(o.CodeValidLamp, "code-valid lamp off in CM during self-test");
            Equal(0, o.ActualSpeedDeciKmh, "CM actual speed needle suppressed during self-test");

            // After self-test ends, the selected CM mode becomes active.
            o = model.Update(20000, code18, 0.0, false, 20000.0, false, false, false, false);
            False(o.SelfTestActive, "self-test finished at 20s");
            False(o.AtpFault, "fault lamp off after self-test");
            Equal(730, o.TargetSpeedDeciKmh, "CM target active after self-test");
            True(o.Running, "CM running lamp on after self-test");
            False(o.ZeroTargetSpeed, "CM nonzero target");
            False(o.CodeValidLamp, "CM still suppresses code-valid lamp after self-test");
            True(o.ActualSpeedDeciKmh == 0, "actual speed at standstill");

            // Back to RM after self-test: RM works and code-valid blinks again.
            True(model.RotateMode(-1), "rotate back to RM after self-test");
            o = model.Update(21000, code18, 50.0, false, 21000.0, false, false, false, false);
            Equal(250, o.TargetSpeedDeciKmh, "RM target active after self-test");
            False(o.Running, "RM running lamp stays off after self-test");
            True(o.CodeValidLamp, "code-valid lamp blinks in RM after self-test");
            Equal(500, o.ActualSpeedDeciKmh, "RM actual speed needle active after self-test");
            True(o.OverspeedAlarm, "RM overspeed alarm active after self-test");
            False(o.SelfTestActive, "self-test remains finished");
        }

        private static void TestTractionPolicy()
        {
            // 0 position cuts traction; EUM/RM/CM leave the driver's power handle untouched.
            True(LcfTractionPolicy.CutTraction(LcfMode.Neutral, false), "0 position cuts traction");
            False(LcfTractionPolicy.CutTraction(LcfMode.EUM, false), "EUM allows manual traction");
            False(LcfTractionPolicy.CutTraction(LcfMode.RM, false), "RM allows traction");
            False(LcfTractionPolicy.CutTraction(LcfMode.CM, false), "CM allows traction");

            // During ATP self-test, traction is cut in every mode.
            True(LcfTractionPolicy.CutTraction(LcfMode.EUM, true), "self-test cuts traction in EUM");
            True(LcfTractionPolicy.CutTraction(LcfMode.Neutral, true), "self-test cuts traction in 0");
            True(LcfTractionPolicy.CutTraction(LcfMode.RM, true), "self-test cuts traction in RM");
            True(LcfTractionPolicy.CutTraction(LcfMode.CM, true), "self-test cuts traction in CM");
        }

        private static void TestCabInterlock()
        {
            // Key switch allowed only at Power N, Reverser N, Brake = off_brake (EB by default).
            True(LcfCabInterlock.IsKeySwitchPositionAllowed(0, 0, 9, 9), "key allowed at N + EB");
            False(LcfCabInterlock.IsKeySwitchPositionAllowed(1, 0, 9, 9), "key blocked with traction");
            False(LcfCabInterlock.IsKeySwitchPositionAllowed(0, 1, 9, 9), "key blocked with reverser forward");
            False(LcfCabInterlock.IsKeySwitchPositionAllowed(0, -1, 9, 9), "key blocked with reverser reverse");
            False(LcfCabInterlock.IsKeySwitchPositionAllowed(0, 0, 8, 9), "key blocked with brake not at off_brake");
            True(LcfCabInterlock.IsKeySwitchPositionAllowed(0, 0, 0, 0), "off_brake=N form allows N + N");

            // Reverser may change only when the brake handle is at reverser_brake (EB by default).
            True(LcfCabInterlock.IsReverserChangeAllowed(9, 9), "reverser allowed at EB");
            False(LcfCabInterlock.IsReverserChangeAllowed(8, 9), "reverser blocked at brake notch 8");
            False(LcfCabInterlock.IsReverserChangeAllowed(0, 9), "reverser blocked at neutral brake");

            // off_brake / reverser_brake settings: N-family -> 0, EB-family/default -> emergency notch.
            Equal(9, LcfCabInterlock.ResolveBrakeNotch("EB", 9), "EB setting");
            Equal(9, LcfCabInterlock.ResolveBrakeNotch("emergency", 9), "emergency setting");
            Equal(0, LcfCabInterlock.ResolveBrakeNotch("N", 9), "N setting");
            Equal(0, LcfCabInterlock.ResolveBrakeNotch("neutral", 9), "neutral setting");
            Equal(0, LcfCabInterlock.ResolveBrakeNotch("0", 9), "zero setting");
            Equal(9, LcfCabInterlock.ResolveBrakeNotch("", 9), "empty setting defaults to EB");
            Equal(9, LcfCabInterlock.ResolveBrakeNotch(null, 9), "null setting defaults to EB");
        }

        private static PsdStation[] MakeStation(double stop = 0.0, bool fault = false)
        {
            return new[]
            {
                new PsdStation
                {
                    Id = 1,
                    Name = "一桥",
                    StopPosition = stop,
                    PlatformLength = 140,
                    HasPlatformDoors = true,
                    StopWindow = 1.0,
                    PsdOpenDelayMs = 2000,
                    PsdCloseDelayMs = 2000,
                    PsdRandomRangeMs = 0,
                    PsdFault = fault,
                },
            };
        }

        private static void TestPsdSimulator()
        {
            PsdSimulator sim = new PsdSimulator(0);
            PsdStation[] stations = MakeStation();
            PsdSnapshot s = sim.Update(0, 0.2, 0.0, false, false, stations, 140, 0.5, false);
            True(s.StopAligned, "stopped within stop window");
            True(s.HasPlatformDoors, "has PSD");
            False(s.IsOpen, "closed initially");
            False(s.IsOperating, "not operating initially");
            False(s.IsOpening, "not opening initially");
            False(s.IsClosing, "not closing initially");
            False(s.IsMoving, "not moving initially");
            False(s.TargetOpen, "no target initially");
            False(s.CommunicationActive, "communication inactive initially");

            // Door opens: PSD opening delay starts; communication is active during opening.
            s = sim.Update(1000, 0.2, 0.0, true, false, stations, 140, 0.5, false);
            True(s.IsOperating, "opening delay operating");
            True(s.IsOpening, "opening state");
            False(s.IsClosing, "not closing while opening");
            False(s.IsMoving, "not moving during opening delay");
            True(s.TargetOpen, "target open during opening delay");
            False(s.IsOpen, "not open before delay");
            True(s.CommunicationActive, "communication active during opening");
            True(s.DoorOpen, "door open target reported");
            False(s.DoorClosing, "door not closing");
            s = sim.Update(2999, 0.2, 0.0, true, false, stations, 140, 0.5, false);
            True(s.IsOperating, "still operating at 1999ms");
            True(s.CommunicationActive, "communication still active at 1999ms");
            False(s.IsOpen, "still closed at 1999ms");
            s = sim.Update(3000, 0.2, 0.0, true, false, stations, 140, 0.5, false);
            False(s.IsOperating, "opening finished");
            False(s.IsOpening, "opening state cleared");
            False(s.IsMoving, "not moving after opening finished");
            True(s.IsOpen, "PSD open after delay");
            True(s.IsClosed == false, "open not closed");
            False(s.CommunicationActive, "communication off once PSD opening completed");

            // Door STARTS closing at 4000: PSD closing delay starts immediately,
            // even though the car doors are still closing (not AreAllClosed yet).
            s = sim.Update(4000, 0.2, 0.0, false, true, stations, 140, 0.5, false);
            True(s.IsOperating, "closing delay starts on close command");
            True(s.IsClosing, "closing state immediately");
            True(s.DoorClosing, "door closing reported");
            True(s.TargetOpen == false, "target closed during closing delay");
            False(s.IsMoving, "not moving during closing delay");
            True(s.CommunicationActive, "communication active when car door starts closing");
            True(s.IsOpen, "still open during close delay");
            s = sim.Update(5000, 0.2, 0.0, false, true, stations, 140, 0.5, false);
            True(s.IsClosing, "still closing at 1000ms");
            True(s.CommunicationActive, "communication active at 1000ms into closing");
            s = sim.Update(5999, 0.2, 0.0, false, true, stations, 140, 0.5, false);
            True(s.IsOperating, "still operating at 1999ms closing");
            True(s.IsOpen, "still open at 1999ms closing");
            True(s.CommunicationActive, "communication active at 1999ms into closing");
            s = sim.Update(6000, 0.2, 0.0, false, true, stations, 140, 0.5, false);
            False(s.IsOperating, "closing finished");
            False(s.IsClosing, "closing state cleared");
            False(s.IsMoving, "not moving after closing finished");
            False(s.IsOpen, "PSD closed after delay");
            True(s.IsClosed, "closed and known");
            True(s.DoorClosing, "car doors are still closing after PSD closed");
            True(s.CommunicationActive, "communication continues while car doors still closing");
            s = sim.Update(6500, 0.2, 0.0, false, false, stations, 140, 0.5, false);
            False(s.DoorClosing, "car doors fully closed");
            False(s.CommunicationActive, "communication stops as soon as car doors fully close");
            True(s.StopAligned, "still aligned");
        }

        private static void TestPsdMovingAndDurations()
        {
            // Start-action delay and movement duration are separate, mirroring the
            // latest CASCO wayside PSD model.
            PsdSimulator sim = new PsdSimulator(0);
            PsdStation[] stations = MakeStation();
            stations[0].PsdOpenDelayMs = 1000;
            stations[0].PsdOpenDurationMs = 1000;
            stations[0].PsdCloseDelayMs = 500;
            stations[0].PsdCloseDurationMs = 1000;

            PsdSnapshot s = sim.Update(0, 0.2, 0.0, false, false, stations, 140, 0.5, false);
            False(s.IsOpen, "closed initially");
            False(s.TargetOpen, "no target initially");
            False(s.IsMoving, "not moving initially");

            // Open requested at t=100: wait 1000ms, then move for 1000ms.
            s = sim.Update(100, 0.2, 0.0, true, false, stations, 140, 0.5, false);
            True(s.IsOperating, "opening scheduled");
            True(s.IsOpening, "opening operation");
            True(s.TargetOpen, "target open");
            False(s.IsMoving, "not moving during start delay");
            False(s.IsOpen, "still closed during start delay");
            True(s.CommunicationActive, "communication on during opening operation");
            s = sim.Update(1099, 0.2, 0.0, true, false, stations, 140, 0.5, false);
            False(s.IsMoving, "still waiting at 999ms");
            False(s.IsOpen, "still closed at 999ms");
            s = sim.Update(1100, 0.2, 0.0, true, false, stations, 140, 0.5, false);
            True(s.IsMoving, "moving starts at delay elapsed");
            True(s.IsOpen, "IsOpen true once moving (not fully closed)");
            True(s.IsOpening, "still opening while moving");
            True(s.CommunicationActive, "communication on while moving");
            s = sim.Update(2099, 0.2, 0.0, true, false, stations, 140, 0.5, false);
            True(s.IsMoving, "still moving at 999ms of motion");
            True(s.IsOpen, "IsOpen stays true while moving");
            s = sim.Update(2100, 0.2, 0.0, true, false, stations, 140, 0.5, false);
            False(s.IsMoving, "motion finished at delay+duration");
            True(s.IsOpen, "fully open");
            False(s.IsOperating, "opening operation finished");
            False(s.IsOpening, "not opening after completion");
            True(s.TargetOpen, "target remains open");
            False(s.CommunicationActive, "communication off after opening completed");

            // Close requested at t=3000 while car doors start closing:
            // wait 500ms, move for 1000ms; IsOpen stays true until fully closed.
            s = sim.Update(3000, 0.2, 0.0, false, true, stations, 140, 0.5, false);
            True(s.IsClosing, "closing scheduled");
            True(s.IsOperating, "closing operation");
            False(s.TargetOpen, "target closed");
            False(s.IsMoving, "not moving during closing start delay");
            True(s.IsOpen, "IsOpen remains true during closing delay");
            True(s.CommunicationActive, "communication on while car doors closing");
            s = sim.Update(3499, 0.2, 0.0, false, true, stations, 140, 0.5, false);
            False(s.IsMoving, "closing wait at 499ms");
            True(s.IsOpen, "still not fully closed at 499ms");
            s = sim.Update(3500, 0.2, 0.0, false, true, stations, 140, 0.5, false);
            True(s.IsMoving, "closing motion starts at 500ms");
            True(s.IsClosing, "still closing operation while moving");
            True(s.IsOpen, "IsOpen stays true during closing motion");
            s = sim.Update(4499, 0.2, 0.0, false, true, stations, 140, 0.5, false);
            True(s.IsMoving, "still moving at 1499ms");
            True(s.IsOpen, "still not fully closed at 1499ms");
            s = sim.Update(4500, 0.2, 0.0, false, true, stations, 140, 0.5, false);
            False(s.IsMoving, "closing motion finished at 1500ms");
            False(s.IsOpen, "fully closed at delay+duration");
            False(s.IsClosing, "closing operation finished");
            True(s.IsClosed, "IsClosed true");
            True(s.DoorClosing, "car doors still closing");
            True(s.CommunicationActive, "communication continues until car doors fully close");
            s = sim.Update(4600, 0.2, 0.0, false, false, stations, 140, 0.5, false);
            False(s.DoorClosing, "car doors fully closed");
            False(s.CommunicationActive, "communication off when car doors fully closed");

            // Long PSD close delay: car doors finish closing while PSD still waits.
            // Communication stops with the car door closing process; it resumes only
            // when the PSD actually starts moving (IsMoving).
            sim = new PsdSimulator(0);
            stations = MakeStation();
            stations[0].PsdOpenDelayMs = 1000;
            stations[0].PsdOpenDurationMs = 0;
            stations[0].PsdCloseDelayMs = 1000;
            stations[0].PsdCloseDurationMs = 1000;
            s = sim.Update(1000, 0.2, 0.0, true, false, stations, 140, 0.5, false);
            s = sim.Update(2000, 0.2, 0.0, true, false, stations, 140, 0.5, false);
            True(s.IsOpen, "opened at delay with duration 0");
            s = sim.Update(3000, 0.2, 0.0, false, true, stations, 140, 0.5, false);
            True(s.IsClosing, "long close delay scheduled");
            True(s.CommunicationActive, "communication during car door closing");
            s = sim.Update(3200, 0.2, 0.0, false, false, stations, 140, 0.5, false);
            True(s.IsOperating, "PSD still waiting to start closing");
            False(s.IsMoving, "not moving during wait");
            False(s.CommunicationActive, "communication off once car doors closed and PSD not moving");
            s = sim.Update(4000, 0.2, 0.0, false, false, stations, 140, 0.5, false);
            True(s.IsMoving, "PSD closing motion starts at 1000ms delay");
            True(s.IsOpen, "ISOpen stays true while closing motion runs");
            True(s.CommunicationActive, "communication on while PSD is moving");
            s = sim.Update(4999, 0.2, 0.0, false, false, stations, 140, 0.5, false);
            True(s.IsMoving, "still moving at 999ms of closing motion");
            s = sim.Update(5000, 0.2, 0.0, false, false, stations, 140, 0.5, false);
            False(s.IsMoving, "closed at delay+duration");
            False(s.IsOpen, "fully closed");
            False(s.CommunicationActive, "communication off after PSD closed");
        }

        private static void TestPsdCommunicationWindow()
        {
            // With a long PSD close delay, the communication lamp must still stop
            // when the car doors finish closing (not continue for the PSD delay).
            PsdSimulator sim = new PsdSimulator(0);
            PsdStation[] stations = MakeStation();
            stations[0].PsdCloseDelayMs = 5000;

            PsdSnapshot s = sim.Update(1000, 0.2, 0.0, true, false, stations, 140, 0.5, false);
            True(s.IsOpening, "opening after door open");
            s = sim.Update(3000, 0.2, 0.0, true, false, stations, 140, 0.5, false);
            True(s.IsOpen, "PSD open after 2000ms");
            s = sim.Update(4000, 0.2, 0.0, false, true, stations, 140, 0.5, false);
            True(s.IsClosing, "closing delay started at car door close command");
            True(s.IsOpen, "PSD still open while waiting 5000ms");
            True(s.CommunicationActive, "communication active during car door closing");
            s = sim.Update(6000, 0.2, 0.0, false, false, stations, 140, 0.5, false);
            True(s.DoorClosing == false, "car doors fully closed at 2000ms");
            True(s.IsOperating, "PSD close delay still running");
            True(s.IsClosing, "PSD still waiting to close");
            True(s.IsOpen, "PSD still open");
            False(s.CommunicationActive, "communication stopped when car doors finished closing");
            s = sim.Update(9000, 0.2, 0.0, false, false, stations, 140, 0.5, false);
            False(s.IsOperating, "PSD closing finished at 5000ms");
            False(s.IsOpen, "PSD closed");
            False(s.CommunicationActive, "communication remains off");
        }

        private static void TestPsdFaultAndWindow()
        {
            PsdSimulator sim = new PsdSimulator(0);
            PsdStation[] stations = MakeStation(fault: true);
            PsdSnapshot s = sim.Update(0, 0.0, 0.0, true, false, stations, 140, 0.5, false);
            True(s.StopAligned, "aligned even with fault");
            True(s.IsFault, "station fault");
            False(s.IsOpen, "faulted PSD cannot open");
            False(s.IsOperating, "faulted PSD not operating");

            sim = new PsdSimulator(0);
            stations = MakeStation();
            s = sim.Update(0, 1.1, 0.0, false, false, stations, 140, 0.5, false);
            False(s.StopAligned, "1.1m outside stop window");
            s = sim.Update(100, 0.5, 0.5, false, false, stations, 140, 0.5, false);
            True(s.StopAligned, "0.5m and 0.5 km/h is aligned");
            s = sim.Update(200, 0.5, 1.0, false, false, stations, 140, 0.5, false);
            False(s.StopAligned, "moving is not aligned");

            s = sim.Update(300, 500.0, 0.0, false, false, stations, 140, 0.5, true);
            True(s.IsFault, "global fault outside station");
            False(s.HasPlatformDoors, "no platform doors in section");
        }

        private static void TestStopAlignmentWithoutPlatformDoors()
        {
            PsdSimulator sim = new PsdSimulator(0);
            PsdStation[] stations =
            {
                new PsdStation
                {
                    Id = 1,
                    Name = "无站台门车站",
                    StopPosition = 500,
                    PlatformLength = 140,
                    HasPlatformDoors = false,
                    StopWindow = 1.0,
                    PsdOpenDelayMs = 2000,
                    PsdCloseDelayMs = 2000,
                },
            };
            PsdSnapshot s = sim.Update(0, 500.0, 0.0, false, false, stations, 140, 0.5, false);
            True(s.StopAligned, "stop aligned without platform doors");
            False(s.HasPlatformDoors, "station has no platform doors");
            False(s.IsOpen, "PSD cannot open");
            s = sim.Update(100, 500.0, 0.0, true, false, stations, 140, 0.5, false);
            False(s.IsOperating, "no PSD action at station without platform doors");
            False(s.CommunicationActive, "no communication lamp without platform doors");
            s = sim.Update(200, 500.0, 0.0, false, true, stations, 140, 0.5, false);
            False(s.CommunicationActive, "no communication lamp while closing without platform doors");
        }

        private static void TestPsdLinkRequiresStopAlignment()
        {
            PsdSimulator sim = new PsdSimulator(0);
            PsdStation[] stations = MakeStation(); // stop 0, window 1.0m, open delay 2000ms

            // Stopped just outside the stop window with doors open: PSD must not link.
            PsdSnapshot s = sim.Update(0, 1.1, 0.0, true, false, stations, 140, 0.5, false);
            False(s.StopAligned, "outside window: not stop aligned");
            False(s.IsOpen, "outside window: PSD stays closed");
            False(s.IsOperating, "outside window: no PSD action scheduled");
            False(s.IsOpening, "outside window: not opening");
            False(s.TargetOpen, "outside window: no target");
            False(s.CommunicationActive, "outside window: no communication");

            // Door already open outside the window stays ignored.
            s = sim.Update(500, 1.1, 0.0, true, false, stations, 140, 0.5, false);
            False(s.IsOperating, "outside window: repeated open target ignored");
            False(s.IsOpen, "outside window: still closed at 500ms");

            // Inside the window but still moving faster than the stopped threshold: not aligned.
            s = sim.Update(600, 0.5, 1.0, true, false, stations, 140, 0.5, false);
            False(s.StopAligned, "moving inside window: not stop aligned");
            False(s.IsOperating, "moving inside window: no PSD action");
            False(s.IsOpen, "moving inside window: PSD stays closed");

            // Stop aligned while doors are still open: relink starts from the alignment moment.
            s = sim.Update(1000, 0.5, 0.0, true, false, stations, 140, 0.5, false);
            True(s.StopAligned, "stopped inside window: aligned");
            True(s.IsOperating, "aligned: opening scheduled");
            True(s.IsOpening, "aligned: opening");
            False(s.IsOpen, "aligned: still closed during opening delay");
            s = sim.Update(3000, 0.5, 0.0, true, false, stations, 140, 0.5, false);
            True(s.IsOpen, "aligned: PSD opens after delay");

            // Leaving alignment by starting to move resets the PSD immediately.
            s = sim.Update(3500, 0.5, 1.0, true, false, stations, 140, 0.5, false);
            False(s.StopAligned, "started moving: not aligned");
            False(s.IsOpen, "started moving: PSD closes/resets immediately");
            False(s.IsOperating, "started moving: no PSD action");
            False(s.CommunicationActive, "started moving: no communication");

            // Re-stop aligned with doors still open: linkage starts again after the open delay.
            s = sim.Update(4000, 0.5, 0.0, true, false, stations, 140, 0.5, false);
            True(s.IsOperating, "re-aligned: relink scheduled");
            s = sim.Update(6000, 0.5, 0.0, true, false, stations, 140, 0.5, false);
            True(s.IsOpen, "re-aligned: PSD opens again");

            // Drifting out of the stop window at zero speed also resets the PSD.
            s = sim.Update(6500, 1.1, 0.0, true, false, stations, 140, 0.5, false);
            False(s.StopAligned, "drifted outside window: not aligned");
            False(s.IsOpen, "drifted outside window: PSD closes/resets");
            False(s.IsOperating, "drifted outside window: no PSD action");

            // A station without platform doors never links even when stop aligned and doors open.
            PsdStation[] noPsdStations =
            {
                new PsdStation
                {
                    Id = 2,
                    Name = "无站台门车站",
                    StopPosition = 100,
                    PlatformLength = 140,
                    HasPlatformDoors = false,
                    StopWindow = 1.0,
                    PsdOpenDelayMs = 2000,
                    PsdCloseDelayMs = 2000,
                },
            };
            sim = new PsdSimulator(0);
            s = sim.Update(0, 100.0, 0.0, true, false, noPsdStations, 140, 0.5, false);
            True(s.StopAligned, "no-PSD station: aligned");
            False(s.HasPlatformDoors, "no-PSD station: no platform doors");
            False(s.IsOperating, "no-PSD station: no linkage");
            False(s.IsOpen, "no-PSD station: PSD stays closed");
        }

        private static void TestPsdMaskInvalidatesWaysideLink()
        {
            PsdSimulator sim = new PsdSimulator(0);
            PsdStation[] stations = MakeStation(); // stop 0, open delay 2000ms

            // Precondition: aligned and doors open -> PSD opens normally.
            PsdSnapshot s = sim.Update(0, 0.2, 0.0, true, false, stations, 140, 0.5, false);
            s = sim.Update(2000, 0.2, 0.0, true, false, stations, 140, 0.5, false);
            True(s.IsOpen, "precondition: PSD open while aligned with doors open");

            // Mask enabled: wayside communication invalid; PSD control unit idle.
            s = sim.Update(2500, 0.2, 0.0, true, false, stations, 140, 0.5, false, outputMasked: true);
            False(s.HasPlatformDoors, "masked: platform-door communication invalid");
            False(s.IsOpen, "masked: PSD not open");
            False(s.IsOperating, "masked: PSD not operating");
            False(s.IsMoving, "masked: PSD not moving");
            False(s.IsOpening, "masked: PSD not opening");
            False(s.IsClosing, "masked: PSD not closing");
            False(s.StopAligned, "masked: stop-aligned communication invalid");
            False(s.CommunicationActive, "masked: PSD communication inactive");
            Equal(0, s.StationId, "masked: no wayside station state");
            False(s.IsFault, "masked: no wayside fault state");

            // While masked, door edges/time updates are ignored; PSD never acts.
            s = sim.Update(2600, 0.2, 0.0, false, true, stations, 140, 0.5, false, outputMasked: true);
            False(s.IsOpen, "masked: closing edge ignored");
            False(s.IsOperating, "masked: no close action while masked");
            False(s.CommunicationActive, "masked: no comm on closing edge");
            s = sim.Update(6000, 0.2, 0.0, true, false, stations, 140, 0.5, false, outputMasked: true);
            False(s.IsOpen, "masked: open edge ignored");
            False(s.IsOperating, "masked: no open action while masked");

            // Unmask while aligned and doors open: communication restored, relink after delay.
            s = sim.Update(7000, 0.2, 0.0, true, false, stations, 140, 0.5, false);
            True(s.HasPlatformDoors, "unmasked: platform-door communication restored");
            True(s.StopAligned, "unmasked: stop-aligned communication restored");
            True(s.IsOperating, "unmasked: PSD opening rescheduled");
            s = sim.Update(9000, 0.2, 0.0, true, false, stations, 140, 0.5, false);
            True(s.IsOpen, "unmasked: PSD opens after delay");
        }

        private static void TestDoorControlPolicy()
        {
            True(LcfDoorControlPolicy.CanOpen(true, true, false, 0.0, 0.5), "key + door enable");
            False(LcfDoorControlPolicy.CanOpen(false, true, false, 0.0, 0.5), "key inactive blocks open");
            False(LcfDoorControlPolicy.CanOpen(true, false, false, 0.0, 0.5), "no door enable blocks open");
            True(LcfDoorControlPolicy.CanOpen(true, false, true, 0.0, 0.5), "bypass allows open without door enable");
            False(LcfDoorControlPolicy.CanOpen(false, true, true, 0.0, 0.5), "bypass does not bypass key");
            False(LcfDoorControlPolicy.CanOpen(true, true, false, 0.6, 0.5), "speed limit blocks open");
            False(LcfDoorControlPolicy.CanOpen(true, false, true, 0.6, 0.5), "bypass does not bypass speed limit");
            True(LcfDoorControlPolicy.CanClose(true), "key active allows close");
            False(LcfDoorControlPolicy.CanClose(false), "key inactive blocks close");
        }

        private static void TestDoorEnableAndPsdLamps()
        {
            True(LcfDoorEnablePolicy.IsDoorEnable(0.0, 0.5), "zero speed enables doors");
            True(LcfDoorEnablePolicy.IsDoorEnable(0.5, 0.5), "stopped threshold enables doors");
            False(LcfDoorEnablePolicy.IsDoorEnable(0.6, 0.5), "moving disables doors");

            LcfOnboardModel model = new LcfOnboardModel();
            LcfSpeedCodes.TryByIndex(18, out LcfSpeedCode code18);
            // At a station without platform doors, aligned/comm lamps stay off,
            // while door enable (zero speed) is still available.
            LcfOnboardOutputs o = model.Update(
                0, code18, 0.0, false, -1,
                psdHasPlatformDoors: false, psdStopAligned: true, psdCommunicationActive: true, psdFault: false,
                doorEnable: true);
            False(o.PsdAligned, "no PSD: aligned lamp off even when stopped at station");
            False(o.PsdCommunication, "no PSD: communication lamp off");
            True(o.DoorEnable, "zero speed still enables doors without PSD");
        }

        private static void TestPsdCommunicationBlink()
        {
            LcfOnboardModel model = new LcfOnboardModel();
            LcfSpeedCodes.TryByIndex(18, out LcfSpeedCode code18);
            // PSD opening/closing in progress: aligned lamp on, communication blinks.
            LcfOnboardOutputs o = model.Update(0, code18, 0.0, false, -1, true, true, true, false);
            True(o.PsdAligned, "PSD aligned");
            True(o.PsdCommunication, "comm on during operation at phase 0");
            o = model.Update(250, code18, 0.0, false, -1, true, true, true, false);
            False(o.PsdCommunication, "comm off during operation at phase 250");
            o = model.Update(500, code18, 0.0, false, -1, true, true, true, false);
            True(o.PsdCommunication, "comm on again at phase 500");

            // Once opening/closing has completed, communication stops while aligned stays lit.
            o = model.Update(1000, code18, 0.0, false, -1, true, true, false, false);
            True(o.PsdAligned, "aligned remains on after operation completes");
            False(o.PsdCommunication, "comm off after operation completes");
        }

        private static void TestDoorStateReader()
        {
            // Doors open: State==Open / IsOpen, no closing time left.
            LcfDoorState state = LcfDoorStateReader.FromRaw(true, true, 0, false);
            True(state.OpenTarget, "open doors: open target");
            False(state.Closing, "open doors: not closing");

            // BVE closing animation: TimeLeftToCompleteClosing>0, AreAllClosed=false.
            // Whether State/IsOpen stay Open or flip immediately, closing must be detected
            // and open target must be false.
            state = LcfDoorStateReader.FromRaw(true, true, 3500, false);
            False(state.OpenTarget, "closing animation: open target off");
            True(state.Closing, "closing animation: closing on");
            state = LcfDoorStateReader.FromRaw(false, false, 3500, false);
            False(state.OpenTarget, "closing animation with immediate State flip: open target off");
            True(state.Closing, "closing animation with immediate State flip: closing on");

            // Fully closed.
            state = LcfDoorStateReader.FromRaw(false, false, 0, true);
            False(state.OpenTarget, "closed: open target off");
            False(state.Closing, "closed: closing off");

            // External control inputs.
            state = LcfDoorStateReader.FromExternal(false, true);
            False(state.OpenTarget, "external closing: open target off");
            True(state.Closing, "external closing: closing on");
            state = LcfDoorStateReader.FromExternal(true, false);
            True(state.OpenTarget, "external open: open target on");
            False(state.Closing, "external open: closing off");
        }

        private static PsdSnapshot UpdateFromControl(
            PsdSimulator sim, double timeMs, PsdStation[] stations, double location = 0.2)
        {
            PsdControlState state = PsdControlInterface.ReadState();
            PsdSnapshot snapshot = sim.Update(
                timeMs, location, 0.0,
                state.DoorOpen, state.DoorClosing,
                stations, 140, 0.5, false,
                state.OpenDelayOverrideMs, state.CloseDelayOverrideMs);
            PsdControlInterface.ConsumeDelayOverrides();
            return snapshot;
        }

        private static void TestPsdExternalControl()
        {
            PsdControlInterface.Reset();
            PsdSimulator sim = new PsdSimulator(0);
            PsdStation[] stations = MakeStation();
            True(LcfDoorStateReader.FromExternal(false, false).AllClosed, "external idle is closed");

            // External open with an explicit 1500ms delay overrides station 2000ms
            // and does not add random jitter.
            PsdControlInterface.Open(1500);
            True(PsdControlInterface.IsExternallyControlled, "external control active");
            True(PsdControlInterface.DoorOpen, "external door open");
            False(PsdControlInterface.DoorClosing, "external door not closing");
            PsdControlState raw = PsdControlInterface.ReadState();
            Equal(1500.0, raw.OpenDelayOverrideMs ?? -1.0, "open delay override pending");
            PsdSnapshot s = UpdateFromControl(sim, 1000, stations);
            True(s.IsOpening, "external open starts PSD opening");
            True(s.CommunicationActive, "communication active during external opening");
            s = UpdateFromControl(sim, 2499, stations);
            False(s.IsOpen, "override 1500ms: still closed at 1499ms");
            True(s.IsOpening, "override 1500ms: still opening at 1499ms");
            s = UpdateFromControl(sim, 2500, stations);
            True(s.IsOpen, "override 1500ms: open at 1500ms");
            False(s.IsOpening, "external opening finished");
            False(s.CommunicationActive, "communication off after opening");

            // External close with closing flag: PSD closes after 500ms, communication
            // stays active throughout the external car-door closing process.
            PsdControlInterface.SetDoorState(openTarget: false, closing: true, delayMs: 500);
            s = UpdateFromControl(sim, 3000, stations);
            True(s.IsClosing, "external close starts at command");
            True(s.DoorClosing, "external closing flag visible");
            True(s.CommunicationActive, "communication active while external doors closing");
            True(s.IsOpen, "PSD still open before 500ms delay");
            s = UpdateFromControl(sim, 3499, stations);
            True(s.IsOpen, "PSD still open at 499ms");
            s = UpdateFromControl(sim, 3500, stations);
            False(s.IsOpen, "PSD closed after 500ms override");
            False(s.IsClosing, "PSD closing finished");
            True(s.DoorClosing, "external doors still closing");
            True(s.CommunicationActive, "communication continues while external doors close");

            // External car doors fully closed -> communication stops.
            PsdControlInterface.SetDoorClosing(false);
            s = UpdateFromControl(sim, 3600, stations);
            False(s.DoorClosing, "external closing flag cleared");
            False(s.CommunicationActive, "communication stops when external doors closed");

            // No delay override: uses station open delay (2000ms) again.
            PsdControlInterface.Open();
            s = UpdateFromControl(sim, 4000, stations);
            True(s.IsOpening, "external open without override");
            s = UpdateFromControl(sim, 5999, stations);
            False(s.IsOpen, "station 2000ms delay: still closed at 1999ms");
            s = UpdateFromControl(sim, 6000, stations);
            True(s.IsOpen, "station 2000ms delay: open at 2000ms");

            // Release returns to BVE control; overrides cleared and no stuck state.
            PsdControlInterface.Release();
            False(PsdControlInterface.IsExternallyControlled, "released external control");
            False(PsdControlInterface.DoorOpen, "released: door open cleared");
            False(PsdControlInterface.DoorClosing, "released: door closing cleared");
            raw = PsdControlInterface.ReadState();
            True(raw.OpenDelayOverrideMs == null, "released: open override cleared");
            True(raw.CloseDelayOverrideMs == null, "released: close override cleared");

            // BVE fallback: doors already closed, PSD closes after station delay.
            s = sim.Update(7000, 0.2, 0.0, false, false, stations, 140, 0.5, false);
            True(s.IsClosing, "after release, falling edge from open target starts PSD close");
            s = sim.Update(8999, 0.2, 0.0, false, false, stations, 140, 0.5, false);
            True(s.IsOpen, "BVE fallback: still open at 1999ms");
            s = sim.Update(9000, 0.2, 0.0, false, false, stations, 140, 0.5, false);
            False(s.IsOpen, "BVE fallback: closed after station 2000ms close delay");
            False(s.CommunicationActive, "BVE fallback: communication off when doors closed");

            PsdControlInterface.Reset();
        }

        private static void TestOutputMaskInterface()
        {
            LcfOutputMaskInterface.Reset();
            try
            {
                False(LcfOutputMaskInterface.IsOutputMasked, "default unmasked");

                LcfOutputMaskInterface.Enable();
                True(LcfOutputMaskInterface.IsOutputMasked, "Enable() masks output");
                LcfOutputMaskInterface.Enable();
                True(LcfOutputMaskInterface.IsOutputMasked, "Enable() is idempotent");

                LcfOutputMaskInterface.Disable();
                False(LcfOutputMaskInterface.IsOutputMasked, "Disable() unmasks output");
                LcfOutputMaskInterface.Disable();
                False(LcfOutputMaskInterface.IsOutputMasked, "Disable() is idempotent");

                LcfOutputMaskInterface.SetOutputMasked(true);
                True(LcfOutputMaskInterface.IsOutputMasked, "SetOutputMasked(true)");
                LcfOutputMaskInterface.SetOutputMasked(false);
                False(LcfOutputMaskInterface.IsOutputMasked, "SetOutputMasked(false)");

                LcfOutputMaskInterface.Enable();
                LcfOutputMaskInterface.Reset();
                False(LcfOutputMaskInterface.IsOutputMasked, "Reset() clears mask");
                LcfOutputMaskInterface.Reset();
                False(LcfOutputMaskInterface.IsOutputMasked, "Reset() is idempotent");
            }
            finally
            {
                LcfOutputMaskInterface.Reset();
            }
        }

        private static void TestOnboardInputMask()
        {
            // Unmasked: real inputs pass through unchanged.
            True(LcfOnboardInputPolicy.EffectiveCabActive(true, false), "unmasked cab active");
            False(LcfOnboardInputPolicy.EffectiveCabActive(false, false), "unmasked cab inactive");
            True(LcfOnboardInputPolicy.EffectiveReverserForward(true, false), "unmasked reverser forward");
            True(LcfOnboardInputPolicy.EffectiveReverse(true, false), "unmasked reverse");
            True(LcfOnboardInputPolicy.EffectiveBrakeApplied(true, false), "unmasked brake applied");
            False(LcfOnboardInputPolicy.EffectiveBrakeApplied(false, false), "unmasked brake released");
            Equal(5, LcfOnboardInputPolicy.EffectivePowerNotch(5, false), "unmasked power notch");

            // Masked: cab inactive + handles N+EB regardless of the real inputs.
            False(LcfOnboardInputPolicy.EffectiveCabActive(true, true), "masked cab inactive");
            False(LcfOnboardInputPolicy.EffectiveReverserForward(true, true),
                "masked reverser neutral (not forward)");
            False(LcfOnboardInputPolicy.EffectiveReverse(true, true),
                "masked reverser neutral (not reverse)");
            True(LcfOnboardInputPolicy.EffectiveBrakeApplied(false, true),
                "masked brake EB when real brake released");
            True(LcfOnboardInputPolicy.EffectiveBrakeApplied(true, true),
                "masked brake EB when real brake applied");
            Equal(0, LcfOnboardInputPolicy.EffectivePowerNotch(5, true), "masked power neutral");
            Equal(0, LcfOnboardInputPolicy.EffectivePowerNotch(0, true), "masked power neutral at 0");

            // Model view while masked: ATP is not ready even in CM with a valid code and speed;
            // no target, no actual needle, no overspeed/protection/buzzer/code-valid lamp.
            LcfOnboardModel model = new LcfOnboardModel();
            LcfSpeedCodes.TryByIndex(18, out LcfSpeedCode code18); // 74/73
            model.RotateMode(+1);
            model.RotateMode(+1); // CM
            const bool masked = true;
            bool cabActive = LcfOnboardInputPolicy.EffectiveCabActive(true, masked);
            bool reverse = LcfOnboardInputPolicy.EffectiveReverse(false, masked);
            bool brakeApplied = LcfOnboardInputPolicy.EffectiveBrakeApplied(false, masked);
            int power = LcfOnboardInputPolicy.EffectivePowerNotch(5, masked);
            // The plugin's UpdateSelfTest sees cabActive=false: inhibited, self-test elapsed -1.
            LcfOnboardOutputs o = model.Update(
                1000, code18, 40.0, reverse, -1,
                true, true, true, false, true,
                brakeApplied, power, atpInhibited: true);
            True(o.AtpInhibited, "masked: ATP not ready");
            False(o.SelfTestActive, "masked: self-test not active");
            False(o.AtpFault, "masked: ATP fault lamp not blinking");
            False(o.CodeValidLamp, "masked: code valid lamp off");
            False(o.Running, "masked: running lamp off");
            False(o.ZeroTargetSpeed, "masked: zero target lamp off");
            False(o.OverspeedAlarm, "masked: no overspeed alarm");
            False(o.OverspeedBuzzer, "masked: no overspeed buzzer");
            False(o.BuzzerSoundActive, "masked: no buzzer sound");
            False(o.ServiceBrakeActive, "masked: no service brake");
            False(o.EmergencyBrakeActive, "masked: no emergency brake");
            Equal(0, o.TargetSpeedDeciKmh, "masked: target speed 0");
            Equal(0, o.ActualSpeedDeciKmh, "masked: actual speed needle 0");
            Equal(3, o.ModePosition, "masked: mode switch position is not masked");
            True(o.TractionCut, "masked: traction cut status from inhibit");
        }

        private static void Run(string name, Action test)
        {
            try
            {
                test();
                passed++;
                Console.WriteLine("[PASS] " + name);
            }
            catch (Exception ex)
            {
                failed++;
                Console.WriteLine("[FAIL] " + name + ": " + ex.Message);
            }
        }

        private static void True(bool condition, string message)
        {
            if (!condition) throw new Exception(message + " (expected true)");
        }

        private static void False(bool condition, string message)
        {
            if (condition) throw new Exception(message + " (expected false)");
        }

        private static void Equal<T>(T expected, T actual, string message)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new Exception(message + ": expected " + expected + ", actual " + actual);
            }
        }
    }
}
