// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Reflection;

namespace Ohman {
    internal static class BoardCompatibilityTests {
        const BindingFlags StaticFields = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        static void Check(bool condition, string description) {
            if (!condition) throw new InvalidOperationException(description);
        }

        static void AddBoards(SortedSet<string> result, IEnumerable<string> boards, string source) {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string board in boards) {
                int id;
                Check(board.Length == 4 &&
                    int.TryParse(board, System.Globalization.NumberStyles.HexNumber,
                        System.Globalization.CultureInfo.InvariantCulture, out id),
                    source + " contains invalid board ID " + board);
                Check(seen.Add(board), source + " repeats board " + board);
                result.Add(board);
            }
        }

        internal static void Run() {
            var boards = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (FieldInfo field in typeof(Families).GetFields(StaticFields))
                if (field.FieldType == typeof(string[])) AddBoards(boards, (string[])field.GetValue(null), field.Name);
            foreach (FieldInfo field in typeof(Platforms).GetFields(StaticFields)) {
                if (field.FieldType == typeof(string[])) AddBoards(boards, (string[])field.GetValue(null), field.Name);
                if (field.FieldType == typeof(Dictionary<string, int>))
                    AddBoards(boards, ((Dictionary<string, int>)field.GetValue(null)).Keys, field.Name);
                if (field.FieldType == typeof(Dictionary<string, int[]>))
                    AddBoards(boards, ((Dictionary<string, int[]>)field.GetValue(null)).Keys, field.Name);
            }
            foreach (PlatformProfile profile in Platforms.Known) AddBoards(boards, profile.Boards, profile.Name);

            var desktopCache = typeof(Platforms).GetField("desktop", StaticFields);
            int original = (int)desktopCache.GetValue(null);
            try {
                desktopCache.SetValue(null, 0);
                var valid = new SystemInfo { Valid = true, ThermalPolicy = 1, DefaultConcurrentTdp = 45, AdapterWatts = 230 };
                foreach (string board in boards) {
                    Check(Platforms.Find(board) != null || Platforms.IsKnownFamily(board, ""),
                        board + " is tracked without a recognized board profile or family.");
                    var profile = Platforms.Generic(board, "", valid, true);
                    Check(profile != null && profile.Boards.Length == 1 && profile.Boards[0] == board,
                        board + " did not resolve its simulated adaptive laptop profile.");
                    var withoutFirmwareData = Platforms.Generic(board, "", new SystemInfo(), true);
                    Check(withoutFirmwareData != null && !withoutFirmwareData.HasPowerGain,
                        board + " enabled adaptive Power Gain with no base power data.");
                    if (Families.In(Families.OmenForceV0, board)) Check(profile.ThermalPolicy == 0, board + " lost its legacy thermal policy.");

                    var engine = new Engine(new DemoHardware(), new Settings { NoPersist = true }) {
                        Board = board, BiosOk = true, Supported = true, Info = valid, P = profile
                    };
                    Check(engine.MaxOffset == 15, board + " lost its +15 W cap.");
                    Check(engine.PowerGainAllowed == (board != "8BCD"), board + " has unexpected eligibility for the direct slider.");
                    engine.OnBattery = true;
                    Check(!engine.PowerGainAllowed, board + " exposed Power Gain on battery.");
                    engine.OnBattery = false;
                    engine.Info = new SystemInfo { Valid = true, DefaultConcurrentTdp = 45, AdapterWatts = 65 };
                    Check(!engine.PowerGainAllowed, board + " exposed Power Gain with a low-wattage adapter.");

                    var slots = Platforms.ZoneSlots(board);
                    if (slots != null) {
                        Check(slots.Length == 4, board + " is missing a keyboard zone slot.");
                        var slotSet = new HashSet<int>(slots);
                        Check(slotSet.SetEquals(new[] { 0, 1, 2, 3 }), board + " has duplicate or invalid keyboard zone slots.");
                    }
                }

                Check(!Platforms.IsKnownFamily("FFFF", "") && Platforms.Generic("FFFF", "", new SystemInfo(), false) == null,
                    "An unidentified system must not acquire write support from missing firmware data.");
                desktopCache.SetValue(null, 1);
                foreach (string board in boards)
                    Check(Platforms.Generic(board, "", valid, true) == null, board + " acquired a laptop profile on desktop chassis.");
            } finally {
                desktopCache.SetValue(null, original);
            }

            Console.WriteLine("Board audit passed for {0} unique board IDs ({1} owner-reported).", boards.Count,
                ((string[])typeof(Platforms).GetField("OwnerReported", StaticFields).GetValue(null)).Length);
        }
    }
}
