"""Regression tests for the platform routing and the required check. Run: python3 .github/scripts/ci_test.py"""
import os
import pathlib
import subprocess
import sys
import tempfile
import unittest

from ci_required import problems
from ci_scope import scope

WINDOWS, MAC, BOTH, NEITHER = (True, False), (False, True), (True, True), (False, False)


class ScopeTests(unittest.TestCase):
    def test_paths(self):
        for paths, expected in (
                (['src/sutty.UI/App.xaml'], WINDOWS),
                (['tests/sutty.Terminal.SelfTest/Program.cs'], WINDOWS),
                (['extensions/schema.json'], WINDOWS),
                (['sutty.slnx', 'global.json'], WINDOWS),
                (['.github/workflows/alpha-release.yml'], WINDOWS),
                (['src/sutty.UI/App.xaml', 'README.md'], WINDOWS),
                (['macOS/Sutty/App.swift'], MAC),
                (['.github/workflows/macos-ci.yml'], MAC),
                (['src/sutty.UI/App.xaml', 'macOS/Sutty/App.swift'], BOTH),
                (['.github/workflows/ci.yml'], BOTH),
                (['.github/scripts/ci_scope.py'], BOTH),
                (['.github/scripts/ci_required.py'], BOTH),
                (['.gitattributes'], BOTH),
                (['README.md', 'macOS/README.md', 'site/index.html'], NEITHER)):
            with self.subTest(paths=paths):
                self.assertEqual(scope(paths), expected)

    def test_merge_ignores_changes_already_on_main(self):
        """A Windows pull request stays Windows-only after a macOS change lands on main."""
        with tempfile.TemporaryDirectory() as folder:
            root = pathlib.Path(folder)

            def git(*args):
                subprocess.run(['git', '-c', 'user.name=test', '-c', 'user.email=test@example.invalid',
                                '-c', 'commit.gpgsign=false', *args], cwd=root, check=True, capture_output=True)

            def commit(path):
                (root / path).parent.mkdir(parents=True, exist_ok=True)
                (root / path).write_text(path)
                git('add', '-A')
                git('commit', '-m', path)

            git('init', '-b', 'main')
            commit('README.md')
            git('checkout', '-b', 'topic')
            commit('src/App.cs')
            git('checkout', 'main')
            commit('macOS/App.swift')
            git('merge', '--no-ff', '-m', 'merge', 'topic')
            output = root / 'output'
            subprocess.run([sys.executable, str(pathlib.Path(__file__).with_name('ci_scope.py')), 'HEAD^1'],
                           cwd=root, check=True,
                           env={**os.environ, 'GITHUB_OUTPUT': str(output),
                                'GITHUB_STEP_SUMMARY': str(root / 'summary')})
            self.assertEqual(output.read_text().split(), ['windows=true', 'macos=false'])


class RequiredTests(unittest.TestCase):
    def blocked(self, windows=True, mac=True, manual=False, **results):
        needs = {'scope': {'result': results.pop('scope', 'success'),
                           'outputs': {'windows': str(windows).lower(), 'macos': str(mac).lower()}}}
        defaults = {'x64': 'success' if windows else 'skipped', 'macos': 'success' if mac and manual else 'skipped'}
        for job in ('governance', 'x64_release'):
            defaults[job] = 'success' if windows and manual else 'skipped'
        for job, result in {**defaults, **results}.items():
            needs[job.replace('_', '-')] = {'result': result}
        return bool(problems(needs, manual))

    def test_expected_results_pass(self):
        for windows, mac in (WINDOWS, MAC, BOTH, NEITHER):
            with self.subTest(windows=windows, mac=mac):
                self.assertFalse(self.blocked(windows, mac))
        self.assertFalse(self.blocked(mac=False, manual=True))

    def test_anything_but_success_blocks_an_applicable_job(self):
        # GitHub has reported 'abandoned' for a job that no hosted runner picked up.
        for result in ('failure', 'cancelled', 'skipped', 'abandoned'):
            for job in ('x64',):
                with self.subTest(job=job, result=result):
                    self.assertTrue(self.blocked(**{job: result}))
            for job in ('governance', 'x64_release', 'macos'):
                with self.subTest(job=job, result=result, manual=True):
                    self.assertTrue(self.blocked(manual=True, **{job: result}))

    def test_failed_routing_blocks(self):
        for result in ('failure', 'cancelled', 'skipped'):
            with self.subTest(result=result):
                self.assertTrue(self.blocked(scope=result))

    def test_job_that_should_not_run_blocks(self):
        self.assertTrue(self.blocked(mac=False, macos='success'))


if __name__ == '__main__':
    unittest.main()
