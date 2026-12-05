# Hunspell dictionaries – third-party licenses

Raffica Write ships three Hunspell dictionaries for spell checking (`src/Raffica.Write.Proofing`): American English, British English and German. The files lie in `src/Raffica.Write.Proofing/Dictionaries/`, are the upstream files unchanged, and are embedded in `Raffica.Write.Proofing`. The licence statements the dictionaries come with lie here. The spell checking engine is the managed port `WeCantSpell.Hunspell` 7.0.1 (see [../wecantspell-hunspell/README.md](../wecantspell-hunspell/README.md)).

## Source

- Project: https://github.com/LibreOffice/dictionaries, folders `en` and `de`, repository commit `79195b017e6d70151337856c59e7d13d311d6630` (retrieved 2026-12-04 from `raw.githubusercontent.com` at that commit).
- The files are byte-identical to the upstream files (LF line endings, `.gitattributes` keeps them as they are). The hashes of the spike of 2026-12-04 (`spikes/write/spell/README.md`) were taken from a Windows checkout that had turned the line endings into CRLF; the hashes below are those of the upstream bytes, which are what is committed.

| File | Used for | SHA-256 |
|---|---|---|
| `en_US.dic` | word list, American English | `f0b1a234bd178bdd01875b2a392a9647f888b8fe879f79c52aae62c2759b3647` |
| `en_US.aff` | affix rules (`SET UTF-8`) | `e746c882dd6f303c2c46e7452804b9201115a6942cfeb15f18f8edf774d2e24e` |
| `en_GB.dic` | word list, British English | `04e90f34f5263bf26780e9c4a442e9ad16584e227af49ddd1b3b21b01df5b29c` |
| `en_GB.aff` | affix rules (`SET UTF-8`) | `0fd6ed120ef28957847d98ba5149b117e27116cf81b5aa36208453f6755a36fd` |
| `de_DE_frami.dic` | word list, German | `4ca3c958b0e5545910999bc246f668840bf8ede3df8e5e6790d05edd5a586c38` |
| `de_DE_frami.aff` | affix rules (`SET ISO8859-1`) | `646bf3333ac69c23e9d794533ee5241d6f755c359e8fe10a648f87613743d594` |

The licence files in this folder are upstream files too, unchanged:

| File | From | SHA-256 |
|---|---|---|
| `README_en_US.txt` | `en/README_en_US.txt` | `168b4c01cb841f766a72f310b065c04d09cff46376c37a81d799593ce751c371` |
| `README_en_GB.txt` | `en/README_en_GB.txt` | `18b5833de60a52ffcb6e5b6b5048bb5a5d910acfecd5b096985b77058223880c` |
| `README_de_DE_frami.txt` | `de/README_de_DE_frami.txt` | `c141f4f79c428b7348b5012836f4ad3db4d124f288f15effc22696dc876512ae` |
| `COPYING_LGPL_v2.1.txt` | `de/COPYING_LGPL_v2.1.txt` (the `en` folder has no LGPL text) | `dc626520dcd53a22f727af3ee42c770e56c97a64fe3adb063799d8ab032fe551` |
| `COPYING_GPLv3` | `de/COPYING_GPLv3` | `8ceb4b9ee5adedde47b31e975c1d90c73ad27b6b165a1dcd80c7c545eb65b903` |

## Licences (as the files say)

| Dictionary | What the files say | Licence text here |
|---|---|---|
| `en_US` | No licence name. `README_en_US.txt`, "COPYRIGHT, SOURCES, and CREDITS": the dictionary comes directly from SCOWL and is under the copyright of SCOWL (a permission notice, Copyright 2000-2018 Kevin Atkinson: permission to use, copy, modify, distribute and sell the word lists for any purpose without fee, provided the notice appears in all copies); the affix file derives from Geoff Kuenning's Ispell and "is covered by his BSD license" (the README quotes the text); the README also holds the Princeton WordNet 1.6 notice and public-domain notes | `README_en_US.txt` |
| `en_GB` | `README_en_GB.txt`: covered by the "original LGPL licence" of Kevin Atkinson's word list, the affix file "also provided under the LGPL"; `en_GB.aff` says "Released under LGPL." and quotes "GNU Lesser General Public License version 2.1" (no "or later"). The README's changelog mentions an LGPL v3 text that is not in the upstream folder. **One LGPL version for the whole is not stated.** | `README_en_GB.txt`, `COPYING_LGPL_v2.1.txt` |
| `de_DE_frami` | `README_de_DE_frami.txt`: "Das Woerterbuch und alle enthaltenen Wortlisten sind lizenziert unter der GNU GPL, Version 2 oder 3." The upstream folder also holds the GPL v2 text, two LGPL texts and an OASIS text; the README names only GPL 2 or 3. Authors: Bjoern Jacke (igerman98), Franz Michael Baumann | `README_de_DE_frami.txt`, `COPYING_GPLv3` (the choice below) |

## Compatibility with GPL-3.0-or-later

- **en_US:** permissive (SCOWL permission notice, Ispell BSD text, WordNet notice), compatible. The README must ship with the data, so it does.
- **en_GB:** the dictionary is data that the program reads, not code linked into it, and Raffica uses it as data under its LGPL statement. The version is not stated as "or later" (the affix file says 2.1), and section 3 of LGPL 2.1 converts a copy to GPL version 2 only, so the conclusion does not rest on that section. The README and the LGPL 2.1 text ship with it. **Open point for the owner (not decided here):** the upstream statements name no single LGPL version (the affix file says 2.1, the README only "LGPL").
- **de_DE_frami:** the README offers GPL 2 or 3; Raffica takes **GPL version 3**, the version of the project's own licence, and ships `COPYING_GPLv3`.
- The dictionaries are used unmodified and are not linked into the program as code. A user may add dictionaries of his own in a later milestone; none are shipped beyond these three.
