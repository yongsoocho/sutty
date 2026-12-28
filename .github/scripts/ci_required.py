"""Decide whether the required check passes. Only the expected result of each job is accepted."""
import json
import os
import sys

JOBS = (('governance', 'windows'), ('x64', 'windows'), ('x64-release', 'windows'), ('macos', 'macos'))
MANUAL_ONLY = ('governance', 'x64-release', 'macos')


def problems(needs, manual):
    if needs['scope']['result'] != 'success':
        return ['Platform detection failed']
    found = []
    for job, platform in JOBS:
        enabled = {'true': True, 'false': False}[needs['scope']['outputs'][platform]]
        expected = 'success' if enabled and (manual or job not in MANUAL_ONLY) else 'skipped'
        actual = needs[job]['result']
        print(f'{job}: expected {expected}, got {actual}')
        # A job that never got a runner is not a success either. Rerun it.
        if actual != expected:
            found.append(f'{job}: expected {expected}, got {actual}')
    return found


if __name__ == '__main__':
    failures = problems(json.loads(os.environ['RESULTS']), os.environ['MANUAL'] == 'true')
    if failures:
        sys.exit('\n'.join(failures))
