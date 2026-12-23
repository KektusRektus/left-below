# Credits

Third-party assets used in this project (file, author, source, licence). Everything not listed here is original
work of the project, code under GPLv3, assets under CC BY-SA 4.0.

| File | Author | Source | Licence |
|------|--------|--------|---------|
| `sim/Numerics/MathUtil.cs`, `Hypot` (ported) | the V8 project authors | https://github.com/v8/v8, `src/builtins/math.tq` | BSD 3-Clause, below |

`reference/index.html` loads three.js (MIT) and two Google fonts (OFL) from the web; neither is in this repository.
The game's fonts are whatever the system has; none is shipped.

## Before a build is given to anybody
- **Music:** the tracks in `game/assets/audio/music/` are placeholders without a licence. They are not in the repository,
  but an export from a machine that has them packs them in. Take them out first.
- **Engine:** a build contains Godot (MIT) and the .NET runtime (MIT). Their notices, and those of the libraries in
  Godot (`Engine.get_license_text()`, `Engine.get_copyright_info()`), have to come with it.
- **This file and `LICENSE`** come with it too, and the source has to be on offer (GPLv3).

## V8 licence (`Hypot`)
```
Copyright 2006-2011, the V8 project authors. All rights reserved.
Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are
met:

    * Redistributions of source code must retain the above copyright
      notice, this list of conditions and the following disclaimer.
    * Redistributions in binary form must reproduce the above
      copyright notice, this list of conditions and the following
      disclaimer in the documentation and/or other materials provided
      with the distribution.
    * Neither the name of Google Inc. nor the names of its
      contributors may be used to endorse or promote products derived
      from this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
"AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT
OWNER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT
LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```
