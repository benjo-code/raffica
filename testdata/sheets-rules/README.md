# What Excel does with colour rules

`excel.jsonl` holds one case a line: a rule (`type`, `op`, `attributes`, `formulas`), the values of the cells below A1 it is laid over (`null` is an empty cell) and `expected`, an `x` for each cell that Excel colours. `ConditionalRulesTests.EveryProbedRuleEqualsExcel` compares each line. All values are made up. Never edit the file by hand: Excel is the rule.

The answers are from Excel 16.0 build 20625 with German regional settings on 2026-12-24 (a Thursday), the day the rules about dates go by: a throwaway script wrote each case into a column of a workbook with inline strings, and `Range.DisplayFormat` of every cell was read through automation. So numbers in a text have a decimal comma. The test leaves out the logical values under a rule that looks for a text, because a German Excel looks for it in `WAHR` and `FALSCH` and Sheets shows `TRUE` and `FALSE`. Not in the file are rules that look for a part of those words only and rules that Excel does not open (`cellIs` without an operator, an array constant).

`scales.jsonl` and `bars.jsonl` hold colour scales and data bars: `xml` is the element inside the rule, `expected` for each cell the colour (`-` for none) or where the bar begins and ends as shares of the cell (`null` for no bar). `ScaleRuleTests` compares each line. The colours come from `Range.DisplayFormat` too. The bars were measured in a picture of the PDF that Excel exports of the sheet, so they are right to half a percent of the width; a bar whose `xml` ends in an extension had the matching `x14` rule in its file (`minLength` 0, `maxLength` 100). Icons and which rule hides the value were read from such pictures by eye and stand in the tests.

What was learned from them is in `Docs/sheets-excel-check.md`, "Colour rules".
