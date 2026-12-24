"""Deterministic Linux sensor and media tests. No real system or session commands."""

from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch

from flowisland import system


class SensorTests(unittest.TestCase):
    def setUp(self):
        root = tempfile.TemporaryDirectory()
        self.addCleanup(root.cleanup)
        self.root = Path(root.name)
        self.sampler = system.Sampler(self.root / "proc", self.root / "sys")
        stub = patch.object(system, "_run", return_value=None)
        self.run_tool = stub.start()
        self.addCleanup(stub.stop)

    def write(self, name, value):
        path = self.root / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(str(value) + "\n", encoding="utf-8")

    def device(self, device_path, **values):
        for key, value in values.items():
            self.write("sys/class/" + device_path + "/" + key, value)

    def test_missing_sources_are_not_zero(self):
        self.assertEqual(self.sampler.sample(), {
            "cpu_name": "CPU", "cpu_percent": None, "cpu_temp": None,
            "ram_used": None, "ram_total": None, "gpus": [],
            "volume": None, "muted": False, "battery": None, "plugged": None,
        })

    def test_compact_modes_sample_only_selected_hardware(self):
        self.write("proc/stat", "cpu 10 0 0 90")
        self.write("proc/meminfo", "MemTotal: 100 kB\nMemAvailable: 40 kB")
        self.device("hwmon/hwmon0", name="coretemp", temp1_input=42000)
        self.device("drm/card0/device", vendor="0x1002", gpu_busy_percent=13)
        self.device("power_supply/BAT0", type="Battery", capacity=67)
        cpu = self.sampler.sample(compact="cpu")
        self.assertEqual(cpu["cpu_temp"], 42)
        self.assertIsNone(cpu["ram_total"])
        self.assertEqual(cpu["gpus"], [])
        self.write("proc/stat", "cpu 30 0 0 170")
        self.assertEqual(self.sampler.sample("cpu")["cpu_percent"], 20)
        ram = self.sampler.sample("ram")
        self.assertEqual(ram["ram_used"], 60 * 1024)
        self.assertIsNone(ram["cpu_temp"])
        self.run_tool.assert_not_called()
        gpu = self.sampler.sample("gpu")
        self.assertEqual(gpu["gpus"][0]["percent"], 13)
        self.assertIsNone(gpu["cpu_name"])
        self.assertIsNone(gpu["ram_used"])
        for snapshot in cpu, ram, gpu:
            self.assertIsNone(snapshot["battery"])
            self.assertIsNone(snapshot["volume"])
        self.assertTrue(all(c.args[0] in ("nvidia-smi", "lspci")
                            for c in self.run_tool.call_args_list))

    def test_cpu_deltas_ignore_guest_and_memory_counts_available(self):
        self.write("proc/cpuinfo", "processor : 0\nmodel name : Example CPU")
        self.write("proc/meminfo", "MemTotal:  4096 kB\nMemFree: 16 kB\nMemAvailable:  1536 kB")
        self.write("proc/stat", "cpu  10 0 30 50 10 0 0 0 5 0\ncpu0 10 0")
        first = self.sampler.sample()
        self.assertIsNone(first["cpu_percent"])
        self.assertEqual(first["cpu_name"], "Example CPU")
        self.assertEqual(first["ram_total"], 4096 * 1024)
        self.assertEqual(first["ram_used"], 2560 * 1024)
        self.write("proc/stat", "cpu  40 0 40 100 20 0 0 0 35 0")
        self.assertEqual(self.sampler.sample()["cpu_percent"], 40)
        self.assertIsNone(self.sampler.sample()["cpu_percent"])
        self.write("proc/stat", "cpu 1 1 1 1")
        self.assertIsNone(self.sampler.sample()["cpu_percent"])
        self.write("proc/stat", "cpu bad 0 0 0")
        self.write("proc/meminfo", "MemTotal: 400 kB\nMemAvailable: 500 kB")
        self.assertIsNone(self.sampler.sample()["ram_used"])
        self.assertIsNone(self.sampler.sample()["cpu_percent"])

    def test_merged_metrics_skip_unrelated_devices(self):
        self.write("proc/meminfo", "MemTotal: 100 kB\nMemAvailable: 40 kB")
        self.device("hwmon/hwmon0", name="coretemp", temp1_input=42000)
        self.device("drm/card0/device", vendor="0x1002", gpu_busy_percent=13)
        snapshot = self.sampler.sample(("cpu", "ram"))
        self.assertEqual(snapshot["cpu_temp"], 42)
        self.assertEqual(snapshot["ram_used"], 60 * 1024)
        self.assertFalse(snapshot["gpus"])
        self.run_tool.assert_not_called()
        snapshot = self.sampler.sample(("ram", "gpu"))
        self.assertEqual(snapshot["gpus"][0]["percent"], 13)
        self.assertIsNone(snapshot["cpu_name"])
        self.assertIsNone(snapshot["volume"])
        self.assertEqual(snapshot["ram_used"], 60 * 1024)

    def test_hottest_core_over_package_and_invalid_readings(self):
        self.device("hwmon/hwmon4", name="coretemp", temp1_label="Package id 0",
                    temp1_input=85000, temp2_label="Core 0", temp2_input=51000,
                    temp3_label="Core 2", temp3_input=60000, temp4_input=99000,
                    temp4_label="Core 3", temp4_fault=1, temp5_label="Core 4", temp5_input=999000)
        self.assertEqual(self.sampler.sample()["cpu_temp"], 60)
        self.device("hwmon/hwmon4", temp2_input="not available", temp3_input=0)
        self.assertEqual(self.sampler.sample()["cpu_temp"], 85)

    def test_amd_measured_die_over_control_value(self):
        self.device("hwmon/hwmon0", name="k10temp", temp1_input=77000, temp1_label="Tctl",
                    temp2_input=56000, temp2_label="Tdie", temp3_input=63750, temp3_label="Tccd1")
        self.assertEqual(self.sampler.sample()["cpu_temp"], 56)
        self.device("hwmon/hwmon0", temp2_input=-1000)
        self.assertEqual(self.sampler.sample()["cpu_temp"], 63.75)

    def test_cpu_thermal_zone_only(self):
        self.device("hwmon/hwmon0", name="amdgpu", temp1_input=72000)
        self.device("hwmon/hwmon1", name="nvme", temp1_input=33000)
        self.device("thermal/thermal_zone0", type="acpitz", temp=80000)
        self.assertIsNone(self.sampler.sample()["cpu_temp"])
        self.device("thermal/thermal_zone1", type="x86_pkg_temp", temp=56125)
        self.assertEqual(self.sampler.sample()["cpu_temp"], 56.125)

    def test_graphics_slot_deduplication_and_sensor_units(self):
        self.device("drm/card0/device", vendor="0x10de", uevent="PCI_SLOT_NAME=0000:01:00.0")
        self.device("drm/card1/device", vendor="0x1002", gpu_busy_percent=22,
                    mem_info_vram_total=4294967296, mem_info_vram_used=512000000,
                    uevent="DRIVER=amdgpu\nPCI_SLOT_NAME=0000:02:00.0")
        self.device("drm/card1/device/hwmon/hwmon3", temp1_input=41300)
        self.device("drm/card1-HDMI-A-1/device", vendor="0x1002")
        self.run_tool.side_effect = lambda cmd, *args, **kw: {
            "nvidia-smi": '00000000:01:00.0, "NVIDIA Test, Ti", 12, 45, 1024, 8192\n',
            "lspci": "0000:02:00.0 VGA compatible controller [0300]: AMD Test [1002:1234] (rev 02)",
        }.get(cmd)
        self.assertEqual(self.sampler.sample()["gpus"], [
            dict(name="NVIDIA Test, Ti", percent=12, temp=45, used=1024**3, total=8 * 1024**3),
            dict(name="AMD Test", percent=22, temp=41.3, used=512000000, total=4294967296),
        ])
        self.sampler.sample()
        self.assertEqual(sum(call.args[0] == "lspci" for call in self.run_tool.call_args_list), 1)

    def test_no_polling_suspended_nvidia_device(self):
        self.device("drm/card2/device", vendor="0x10de", product_name="NVIDIA mobile")
        self.device("drm/card2/device/power", runtime_status="suspended")
        self.assertEqual(self.sampler.sample()["gpus"], [
            dict(name="NVIDIA mobile", percent=None, temp=None, used=None, total=None),
        ])
        self.assertNotIn("nvidia-smi", [call.args[0] for call in self.run_tool.call_args_list])

    def test_unsupported_gpu_fields(self):
        self.run_tool.side_effect = lambda cmd, *args, **kw: (
            "00000000:05:00.0, NVIDIA Test, [N/A], NaN, N/A, [Not Supported]\n"
            if cmd == "nvidia-smi" else None)
        self.assertEqual(self.sampler.sample()["gpus"], [
            dict(name="NVIDIA Test", percent=None, temp=None, used=None, total=None),
        ])

    def test_power_and_pipewire(self):
        self.device("power_supply/mouse", type="Battery", scope="Device", capacity=2)
        self.device("power_supply/BAT0", type="Battery", capacity=67, status="Discharging")
        self.run_tool.side_effect = lambda cmd, *args, **kw: (
            "Volume: 0.55 [MUTED]" if cmd == "wpctl" else None)
        sample = self.sampler.sample()
        self.assertEqual((sample["battery"], sample["plugged"]), (67, False))
        self.assertEqual((sample["volume"], sample["muted"]), (55, True))
        self.device("power_supply/AC", type="Mains", online=1)
        self.assertTrue(self.sampler.sample()["plugged"])

    def test_pulse_fallback_does_not_change_volume(self):
        self.run_tool.side_effect = lambda cmd, opt, *args, **kw: {
            "get-sink-volume": "Volume: front-left: 32768 /  50% / -18.06 dB",
            "get-sink-mute": "Mute: yes",
        }.get(opt)
        self.assertEqual(system._volume(), (50, True))
        self.assertEqual([c.args[1] for c in self.run_tool.call_args_list],
                         ["get-volume", "get-sink-volume", "get-sink-mute"])


class MediaTests(unittest.TestCase):
    @patch.object(system, "_run")
    def test_playing_over_paused_and_stopped(self, command):
        command.return_value = (
            "vlc\x1fvlc\x1fPaused\x1f暂停\x1f艺术家\x1e\n"
            "mpv\x1fmpv\x1fStopped\x1f结束\x1f\x1e\n"
            "browser.instance_100\x1fbrowser\x1fPlaying\x1f曲名\n测试\x1f乐队\x1e\n")
        self.assertEqual(system.media(), {
            "player": "browser.instance_100", "title": "曲名 测试",
            "artist": "乐队", "playing": True,
        })
        self.assertEqual(command.call_count, 1)

    @patch.object(system, "_run")
    def test_paused_and_malformed_sessions(self, command):
        command.return_value = "bad record\x1e\n\x1fvlc\x1fPaused\x1f曲名\x1f\x1e\n"
        self.assertEqual(system.media(),
                         dict(player="vlc", title="曲名", artist="", playing=False))
        command.return_value = "mpv\x1fmpv\x1fStopped\x1f曲名\x1f\x1e"
        self.assertEqual(system.media(), {})

    @patch.object(system, "_run", return_value="")
    def test_targeted_controls_only(self, command):
        for action in ("next", "play-pause", "previous"):
            self.assertTrue(system.media_control("app.instance_42", action))
            command.assert_called_with("playerctl", "--player=app.instance_42", action)
        for player in ("", "vlc,mpv", "*", "--all-players", "name\n", "a;command"):
            self.assertFalse(system.media_control(player, "play-pause"))
        self.assertFalse(system.media_control("vlc", "volume"))
        self.assertEqual(command.call_count, 3)

    @patch.object(system.subprocess, "run")
    def test_missing_tool_and_timeout(self, run):
        run.side_effect = FileNotFoundError()
        self.assertEqual(system.media(), {})
        run.side_effect = subprocess.TimeoutExpired("playerctl", 1)
        self.assertFalse(system.media_control("vlc", "next"))
        self.assertFalse(run.call_args.kwargs.get("shell", False))
        self.assertLess(run.call_args.kwargs["timeout"], 3)


if __name__ == "__main__":
    unittest.main()
