The AX310 USB protocol details in `src/Deck` (report layout, register addresses, screen chunk format, start-up
sequence) come from https://github.com/christianparpart/ax310, Copyright 2026 Christian Parpart, Apache License 2.0
(https://www.apache.org/licenses/LICENSE-2.0). They were reimplemented in C#, and the start-up sequence was cut down
so that it does not write any audio settings. Not affiliated with AVerMedia.

The layout of the Windows interface for an output per app (`src/Audio/Routing.cs`) is known from
https://github.com/File-New-Project/EarTrumpet, which has its own licence. Only the layout was used, no code was copied.
