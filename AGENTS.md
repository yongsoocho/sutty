# GUI testing

- Launch a separate test window and keep the process handle returned by the launch. Leave existing applications, windows, and sessions running.
- Scope UI Automation to the test window and verify the window belongs to the test process. For keyboard or mouse input, activate the test window and confirm that it has focus immediately before sending input. If focus cannot be confirmed, skip that input.
- Close only the window or process started by the test. Run MSIX install and upgrade tests in a disposable Windows profile.
