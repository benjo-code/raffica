# Spike: Hunspell on Native AOT (milestone 4.6c)

Throwaway code. Question: can `WeCantSpell.Hunspell` (a managed port of Hunspell) carry spelling in Raffica Write on Native AOT, with the LibreOffice dictionaries for English (US, UK) and German, within the go criteria of the plan (`Docs/superpowers/plans/2026-12-03-milestone-04-6c-spelling.md`, Task 1)? The result and the decision are in `Docs/DECISIONS.md`, "Raffica Write: the Hunspell engine (M4.6c)".

## Run

The dictionaries are not in the repository. Put `en_US.*`, `en_GB.*` and `de_DE_frami.*` (`.dic` and `.aff`) from the pinned commit below into one folder, then:

```
dotnet run -c Release -- <folder> [runs]
dotnet publish -c Release -r win-x64 -o <out>      # Native AOT, needs "Microsoft Visual Studio\Installer" on PATH
<out>\spell-spike.exe <folder> [runs]
```

Search the publish log for `IL[23][0-9]{3}`. The program checks a handful of known right and wrong words per language, then `Check` of 7,000 words (three mixes: 5 percent wrong, all right, 43 percent wrong) and `Suggest` of 300 misspelled words, from words made at run time out of the dictionary's own stems (xorshift, seed 4242; a misspelling deletes, swaps or replaces one inner letter and is kept only when `Check` rejects it). It prints load time, working set and median and 95th percentile times. It never registers `CodePagesEncodingProvider`.

## Sources and hashes

Source: https://github.com/LibreOffice/dictionaries, commit `79195b017e6d70151337856c59e7d13d311d6630` (retrieved 2026-12-04, shallow sparse clone, `en` and `de` folders).

| File | SHA-256 | `SET` |
|---|---|---|
| `en/en_US.dic` | `9ec9599fad97c4161bc5c8ab8da5b9df42b824114daf4c9b3fd5df42fb4e706b` | |
| `en/en_US.aff` | `3be60c620fbc0cc273aba783b4e58c7252150ca3cc10a9337fe376558e2d4075` | UTF-8 |
| `en/en_GB.dic` | `c2d1f8b706be0e71ec396c11bff081cad69ad55d5778147f9faf403625e3f5fc` | |
| `en/en_GB.aff` | `393611a66075351c76a8ed820b51a00f07716db24f697b898997bd88fb0b71bc` | UTF-8 |
| `de/de_DE_frami.dic` | `5dca6050ba04775e59f048e85bd0368feadd59f9e582c55efb31ca791f3307af` | |
| `de/de_DE_frami.aff` | `58ee154c455f121f2c48555e156e5c4215d9c93c67be58be7189c7541b65b278` | ISO8859-1 |
| `de/COPYING_GPLv3` | `0b383d5a63da644f628d99c33976ea6487ed89aaa59f0b3257992deac1171e6b` | |
| `en/README_en_US.txt` (the licence file of `en_US`, must ship) | `55b40d29dca1ee2ab4a71fdd5ec6fe597632bd09413e13596f6651589de34cfa` | |
| `en/README_en_GB.txt` (the licence statement of `en_GB`, must ship) | `0707d1d600e122a3cc71fe8f3c414ad9843fc460da54d929910415f21d29f3f5` | |
| `de/README_de_DE_frami.txt` (the licence statement of German, must ship) | `27cf9dadbc4e7b919e755d67aa649aa209a0248be7e688eaed378a1550192350` | |
| `de/COPYING_LGPL_v2.1.txt` (the LGPL 2.1 text; ship it with `en_GB`, the repository has no LGPL text in `en`) | `1e7e6bae5a5bde32f1ae5a7c37a082d1ab03cf89354f7f936ac40be9e39a6531` | |
| `de/COPYING_GPLv2` | `a74a8db8e68b08e181694ed6766a2f5abddaaa8f767e30a70c91f2dba8be0e3f` | |
| `en/license.txt` (GNU GPL version 2 text, not the licence of the English data, see below) | `281b556f40be115b1bc4a948971a3f4676c922fab69750e78eb3bd3d0150287c` | |

## Licences (as the files say)

| Item | What the files say | Where | Compatible with GPL-3.0-or-later |
|---|---|---|---|
| `en_US` | No SPDX name. `README_en_US.txt`, "COPYRIGHT, SOURCES, and CREDITS": the dictionaries "come directly from SCOWL and is thus under the same copyright of SCOWL"; the collective work is "Copyright 2000-2018 by Kevin Atkinson" under a permission notice ("Permission to use, copy, modify, distribute and sell these word lists ... for any purpose is hereby granted without fee, provided that the above copyright notice appears in all copies ..."); the affix file derives from Geoff Kuenning's Ispell "and as such is covered by his BSD license" (the file quotes the Ispell BSD text, "Redistribution and use in source and binary forms ..."); further notices inside the README: Princeton WordNet 1.6 licence, public-domain lists. So: SCOWL permission notice (MIT-style, no name in the file) plus the Ispell BSD text plus the WordNet notice, all in `README_en_US.txt` | `en/README_en_US.txt` (lines "COPYRIGHT, SOURCES, and CREDITS" to the end) | yes (permissive); the README must ship with the data |
| `en_GB` | `README_en_GB.txt`: "thus is covered by his original LGPL licence" (Kevin Atkinson's word list) and the affix file "is also provided under the LGPL". `en_GB.aff` line 3: "Released under LGPL." and, in the Ispell-derived rules, a notice "GNU Lesser General Public License version 2.1 as published by the Free Software Foundation" (no "or later"). The changelog of the README says "Added the LGPL_V3 License .txt into the Extension" (2019-03-01), but that file is **not** in the repository folder. So the README names "LGPL" with no version, the affix file says 2.1, a changelog line says a v3 text exists elsewhere. **Not stated: one version for the whole.** | `en/README_en_GB.txt`, `en/en_GB.aff` | LGPL-2.1 section 3 allows a copy to be used under any version of the GPL, and the dictionary is data read by the program, not linked code; fine with GPL-3.0-or-later. Flag: ship the README and the two statements, cite "LGPL (2.1 per the affix file)". |
| `de_DE_frami` | `README_de_DE_frami.txt` (ISO-8859-1 text): "Das Woerterbuch und alle enthaltenen Wortlisten sind lizenziert unter der GNU GPL, Version 2 oder 3." The folder holds `COPYING_GPLv2`, `COPYING_GPLv3`, `COPYING_LGPL_v2.0.txt`, `COPYING_LGPL_v2.1.txt` and `COPYING_OASIS.txt`, but the README names only GPL 2 or 3. Authors: Bjoern Jacke (base, igerman98), Franz Michael Baumann (extension). | `de/README_de_DE_frami.txt`, `de/COPYING_*` | Choose **GPL version 3** (ship `COPYING_GPLv3`): the project is GPL-3.0-or-later and the README offers 3. |
| WeCantSpell.Hunspell 7.0.1 (nuget.org, SHA-256 of the `.nupkg` `2cdbac31adefa4bbe0048266ea32275be7f802139e8f70754ded265f0e33ed45`) | Nuspec: `<license type="file">license.txt</license>`, no SPDX expression. `license.txt`: "this license is inherited from the original Hunspell project ... Version: MPL 1.1/GPL 2.0/LGPL 2.1", with the alternative "GNU General Public License Version 2 or later (the "GPL"), or the GNU Lesser General Public License Version 2.1 or later (the "LGPL")". No dependencies for `net10.0` (only the `netstandard2.0` group has System.Memory and System.Runtime.CompilerServices.Unsafe). The package has no `CodePagesEncodingProvider` reference. | `license.txt` inside the package | Choose **GPL 2.0 or later**: allowed by the file and compatible with GPL-3.0-or-later. Record the choice in `third-party/licenses.json` (the field is a file licence, not an SPDX id; use the expression `MPL-1.1 OR GPL-2.0-or-later OR LGPL-2.1-or-later`, chosen `GPL-2.0-or-later`). |

Open point for the owner (flagged, not decided here): `en_GB` does not state one LGPL version consistently, and the upstream LGPL v3 text it mentions is not in the repository.

The program exits 1 when a known word is answered wrongly or when any of the 300 misspelled words gets no suggestion (by design all 300 must be answered).
