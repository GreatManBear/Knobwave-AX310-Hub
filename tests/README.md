# Tests

In Git Bash, with the .NET 10 SDK and Python 3. No deck needed. The tests make no sound and type or open nothing on the PC.

```
tests/run.sh                # everything, 2 to 3 minutes
tests/run.sh lights knobs   # only some
```

The audio test needs a sound output; it plays silence and changes only its own volume. Logs and a picture of every page end up in `tests/out`. The names are listed at the top of `run.sh`.

| File | |
| --- | --- |
| `home/` | A made-up Google Home page: locks, lights, a doorbell. Its PINs are invented. |
| `home_assistant.py` | A made-up Home Assistant. |
| `installer.py` | Installs, updates and removes `Knobwave-Setup.exe` in a test folder. |

## Switches

| | |
| --- | --- |
| `Knobwave.exe --sim` | A window instead of a deck: mouse for touch, wheel for knobs, keys 1 to 4 for the buttons |
| `Knobwave.exe --shots <folder>` | No deck and no window: saves pictures of the pages |
| `AX310_TEST=<name>` | With `--shots`: runs one test |
| `AX310_PART=<name>` | A part of a test |
| `AX310_DIR=<folder>` | Another folder for settings and log |
| `AX310_HA=<address>` | The made-up Home Assistant |
| `AX310_HOME=<folder>` | The made-up Google Home page |

The tests themselves are in `src/Program.cs`.
