"""Route the tested merge tree. --no-renames includes both sides of moves."""
import os
import subprocess
import sys


def scope(paths):
    windows = mac = False
    for path in paths:
        if path.startswith('macOS/') or path.startswith('.github/workflows/macos-'):
            mac |= not path.endswith('.md')
        elif path.startswith(('src/', 'tests/', 'extensions/')):
            windows = True
        elif path.startswith('docs/evidence/'):
            windows = True
        elif path.endswith('.md') or path.startswith(('docs/', 'site/', '.github/ISSUE_TEMPLATE/')):
            continue
        elif path in ('.github/workflows/ci.yml', '.github/scripts/ci_scope.py',
                      '.gitattributes', '.gitmodules'):
            windows = mac = True
        elif path.startswith(('.github/actions/', '.github/scripts/ci_')):
            windows = mac = True
        else:
            windows = True
    return windows, mac


if __name__ == '__main__':
    if len(sys.argv) == 1:
        selected = True, False  # Manual Windows regression
    else:
        diff = subprocess.check_output(['git', 'diff', '--name-only', '-z', '--no-renames',
                                        sys.argv[1], 'HEAD', '--'])
        selected = scope(os.fsdecode(diff).split('\0')[:-1])
    with open(os.environ['GITHUB_OUTPUT'], 'a') as outputs, open(os.environ['GITHUB_STEP_SUMMARY'], 'a') as summary:
        for platform, enabled in zip(('windows', 'macos'), selected):
            print(f'{platform}={str(enabled).lower()}', file=outputs)
            print(f"- {platform}: {'required' if enabled else 'not applicable'}", file=summary)
