"""Checks the model watcher without starting a model. Run: python -B -m unittest discover -s tools/ai"""
import contextlib
import io
import sys
import threading
import unittest
from unittest import mock

import run

NAMES = [model[1] for model in run.MODELS]


class Process:
    def __init__(self, code=None):
        self.code = code

    def poll(self):
        return self.code


class WatchTests(unittest.TestCase):
    def watch(self, rounds, processes, relaunch, **patches):
        """Run the watcher for a number of rounds and return the restarts and what it printed."""
        launched, text = [], io.StringIO()
        stopping = mock.Mock(spec=threading.Event)
        stopping.is_set.return_value = False
        stopping.wait.side_effect = [False] * rounds + [True]

        def launch(binary, keyfile, model):
            launched.append(model[1])
            return relaunch(model[1])

        settings = {"launch": launch, "healthy": lambda port: True, **patches}
        with mock.patch.multiple(run, **settings), contextlib.redirect_stdout(text):
            run.watch("server", "key", processes, stopping)
        return launched, text.getvalue()

    def test_a_model_that_keeps_failing_does_not_use_up_the_others_attempts(self):
        processes = {name: Process(1 if name == "bge-m3" else None) for name in NAMES}
        stops = iter(range(100))

        def relaunch(name):
            # The guard model stops for the first time long after the first model was given up.
            if next(stops) == 4:
                processes["qwen3guard"].code = 1
            return Process(1 if name == "bge-m3" else None)

        launched, text = self.watch(12, processes, relaunch)
        self.assertEqual(launched.count("bge-m3"), run.RESTARTS)
        self.assertEqual(launched.count("qwen3guard"), 1)
        self.assertEqual(launched.count("qwen3-instruct"), 0)
        self.assertEqual(text.count("bge-m3 stopped 6 times and stays off"), 1)
        self.assertIn("qwen3guard ready again", text)

    def test_another_model_is_restarted_after_one_was_given_up(self):
        processes = {name: Process(1) for name in NAMES}
        launched, text = self.watch(12, processes, lambda name: Process(1))
        self.assertEqual({name: launched.count(name) for name in NAMES}, dict.fromkeys(NAMES, run.RESTARTS))
        for name in NAMES:
            self.assertIn(f"{name} stopped 6 times and stays off. {run.WITHOUT[name]}", text)

    def test_steady_running_gives_the_attempts_back(self):
        processes = {name: Process(1 if name == "bge-m3" else None) for name in NAMES}
        clock = mock.Mock()
        clock.monotonic.side_effect = iter(range(0, 10**7, run.STEADY + 1))
        running = []

        def relaunch(name):
            running.append(Process())
            return running[-1]

        # Every round after "ready again" is longer than the steady time. Then the model stops once more.
        real_wait = iter(range(100))
        launched, text = [], io.StringIO()
        stopping = mock.Mock(spec=threading.Event)
        stopping.is_set.return_value = False

        def wait(_):
            turn = next(real_wait)
            if running and turn % 3 == 0:
                running[-1].code = 1
            return turn == 40

        stopping.wait.side_effect = wait
        with mock.patch.multiple(run, launch=lambda b, k, m: (launched.append(m[1]), relaunch(m[1]))[1], healthy=lambda port: True, time=clock), \
                contextlib.redirect_stdout(text):
            run.watch("server", "key", processes, stopping)
        self.assertGreater(len(launched), run.RESTARTS)
        self.assertNotIn("stays off", text.getvalue())

    def test_a_failed_launch_counts_as_an_attempt(self):
        processes = {name: Process(1 if name == "bge-m3" else None) for name in NAMES}

        def relaunch(name):
            raise OSError(8, "Not enough memory")

        launched, text = self.watch(12, processes, relaunch)
        self.assertEqual(len(launched), run.RESTARTS)
        self.assertIn("bge-m3 could not be started: Not enough memory", text)
        self.assertIn("stays off", text)


class StartTests(unittest.TestCase):
    def start(self, *flags, taken):
        def require_free(ports):
            if taken in ports:
                raise SystemExit(f"Port {taken} is in use.")

        with mock.patch.object(sys, "argv", ["run.py", *flags]), mock.patch.object(run, "require_free", require_free), \
                mock.patch.object(run, "install", side_effect=RuntimeError("unpacked")) as install:
            try:
                run.main()
            except (SystemExit, RuntimeError) as error:
                return str(error), install.called

    def test_a_second_start_explains_itself_before_touching_files_in_use(self):
        for flags in ([], ["--models-only"], ["--download-only"]):
            self.assertEqual(self.start(*flags, taken=18782), ("Port 18782 is in use.", False))
        self.assertEqual(self.start(taken=run.WEB_PORT), (f"Port {run.WEB_PORT} is in use.", False))

    def test_the_site_port_matters_only_when_the_site_is_started(self):
        for flag in ("--models-only", "--download-only"):
            self.assertEqual(self.start(flag, taken=run.WEB_PORT), ("unpacked", True))


if __name__ == "__main__":
    unittest.main()
