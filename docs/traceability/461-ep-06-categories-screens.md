# Traceability: issue #461, categories screens (EP-06, slice S2)

Requirements: [docs/requirements/461-ep-06-categories-screens.md](../requirements/461-ep-06-categories-screens.md)
(it narrows [the #460 stories](../requirements/460-ep-06-categories.md); only the screen parts are mapped here).

Gate G5, re-check 2026-12-29 on `4905bea`. **PASS:** the 14 gaps of the first run are closed; every row maps to a
test, none is manual.

## Run results

Run by the orchestrator, nothing re-run for G5. On `4905bea`: `npm test` 1737/1737; E2E run 3 942/942 in Firefox and
Chromium, zero axe violations; .NET fast lane 3569/3569. The integration and AppHost results of `2746e92` stand (no
server file changed). The test names below were read from the files, not listed by a runner.

## Files

All under `src/Decisya.Web/`.

| Short | File | Lane |
| --- | --- | --- |
| CAT | `e2e/categories.spec.ts` | E2E (stubbed) |
| TRX | `e2e/transactions.spec.ts` | E2E (stubbed) |
| STO | `e2e/storage.spec.ts` | E2E (stubbed) |
| JRN | `e2e/transactions-journey.spec.ts`, `transactions journey on the real stack` | E2E (real stack) |
| AXE | `e2e/axe.spec.ts`, one test per row of `e2e/audited-pages.ts` | E2E (axe) |
| CB | `src/categories/categories-boundary.test.ts` | Unit (source rule) |
| CM | `src/categories/category-model.test.ts` | Unit |
| TB | `src/transactions/transactions-boundary.test.ts` | Unit (source rule) |
| TM | `src/transactions/category-model.test.ts` | Unit |
| API | `src/api/ledger.test.ts` | Unit |
| CON | `src/api/ledger-contract.test.ts` | Contract (Vitest) |
| AP | `src/audited-pages.test.ts` | Unit |
| TJ | `src/transactions-journey.test.ts` | Unit |

## Traceability

### Criteria delivered from the #460 file

| Story | Scenario (screen part) | Test(s) | Lane |
| --- | --- | --- | --- |
| 1 | An owner or a member creates both levels | owner: CAT `the seven writes: ...`; member: CAT `a member creates both levels in an empty space, and the use reads 1 of 5` | E2E |
| 1 | The name is kept as typed | CAT `the seven writes: ...` (sent as typed, shown trimmed, `<b>` as text) | E2E |
| 1 | A name already in use | CAT `create, name in use: ...`, `rename, name in use: ...`, `move, name in use: ...`; client mapping for sub-categories: API `maps the refusal: %s` (`add, name`, `add, in use`, `sub rename, name`, `sub rename, in use`) | E2E, Unit |
| 1 | The sixth category is refused | CAT `create, category limit: ...`, `create, limit with no number: ...` | E2E |
| 1 | The sixth sub-category | CAT `add, sub-category limit: ...` | E2E |
| 1 | Deleting frees a place | CAT `deleting at the limit frees a place` | E2E |
| 1 | A space above the limits keeps everything | listed, "7 of 5": CAT `a space above the limits lists everything`; refusal: CAT `create, category limit: ...`; assignable: TRX `a space above the limits offers and assigns every entry` | E2E |
| 2 | A rename shows on every transaction that uses it | TM `shows the category, both levels, or the category alone when the sub-category is missing` (names come from the list by id); TRX `each kind of line: ...`; CAT `the seven writes: ...` | Unit, E2E |
| 2 | A change of letter case only is a rename | CAT `the seven writes: ...` (the name form compares nothing on the client, so no case rule exists to test apart) | E2E |
| 2 | A refused rename changes nothing | CAT `rename, invalid name: ...`, `rename, name in use: ...`, `rename, unchanged: ...` | E2E |
| 2 | A member cannot rename | CAT `a member gets the create controls only` | E2E |
| 3 | Add a transaction with each of the three choices | nothing: TRX `sends the exact request with the antiforgery header and says what was added` (no category members); both: TRX `an add and an edit send the choice with the antiforgery header (M461-05 d)`; line texts: TRX `each kind of line: ...`; add with a category only: TRX `an add with a category only shows the category alone` | E2E |
| 3 | An edit changes only the category choice | Uncategorised to a category: TRX `an add and an edit send the choice ...`; to both levels: JRN (`choice-assigned-listed`); the other rows, and removing the choice: TRX `a person narrows, changes and removes a choice, and sees it on the line` | E2E |
| 3 | A member assigns to the owner's transaction | TRX `a member assigns a category to a transaction` (a line another member created) | E2E |
| 3 | A balance adjustment carries no category | TRX `a balance adjustment has no category control and its edit sends the five members only (M461-04 d)`, `each kind of line: ...`; TM `shows nothing for a balance adjustment` | E2E, Unit |
| 3 | An income takes the same list | TRX `an income takes the same list` | E2E |
| 3 | The choice survives other changes | amount change with no list: TRX `with no list: lines say so, ...`; amount change with the list, and a move to "JPY": TRX `the choice stays through an amount change and a move to a JPY account` | E2E |
| 3 | Undo of a transaction delete restores the choice | TRX `undo brings the line back with its category and sub-category` | E2E |
| 3 | The controls list the space's choices | TRX `the controls list the choices, preselect none and reset the sub-category`; TM `keep the server order, start with the fixed option and isolate each name` | E2E, Unit |
| 3 | With no category yet | TRX `with no category yet the form offers Uncategorised and a link to the categories page` | E2E |
| 3 | A choice deleted while the form is open | the four stale rows below | E2E |
| 4 | A move takes the transactions with it | TM `follows a moved sub-category to the parent the list holds`; TRX `each kind of line: ...`; CAT `the seven writes: ...` | Unit, E2E |
| 4 | A refused move changes nothing | CAT `move, name in use: ...`, `move, unchanged: ...`, `move, sub-category limit: ...`, `move of a deleted entry: ...` | E2E |
| 4 | A member cannot move | CAT `a member gets the create controls only` | E2E |
| 5 | The confirmation states what it affects | CAT `the confirmation states what a category delete affects: 0`, `: 1`, `: 12`; `a double click and two Enter presses send one DELETE; ...` (Escape, focus) | E2E |
| 5 | Deleting a category uncategorises | JRN (`category-deleted-uncategorised`); CAT `the seven writes: ...` | E2E |
| 5 | Deleting a sub-category keeps the category | JRN (`subcategory-deleted-keeps-category`); CAT `deleting removes exactly the confirmed "Water", the one under "Travel" (M461-02 b)`; CM `takes the name, the parent and the count from the entry it is given` | E2E, Unit |
| 5 | A second delete | CAT `delete of a deleted entry: ...` | E2E |
| 7 | The page lists both levels and the limit use | CAT `shows both levels in the server order, with counts, limit use, title and focus`; `e2e/capabilities.spec.ts` and AP (navigation entry) | E2E, Unit |
| 7 | Controls by role | CAT `an owner has Rename and Delete on every entry and Move on every sub-category`, `a member gets the create controls only`, `a failed role lookup gets the create controls only` | E2E |
| 7 | The result of an action is announced | CAT `the seven writes: ...` (status and focus per action) | E2E |
| 7 | At a limit | CAT `create, category limit: ...`, `add, sub-category limit: ...` | E2E |
| 7 | An empty space (without the offer condition) | CAT `an empty space says so and offers the create control` | E2E |
| 7 | A name never leaves (title, URL, web storage, client log) | STO `category names are text, and reach no title, address, history state or web storage`, `category names on a line and in the controls are text and stay out of the address and storage`; CB `has no console.`; TB (R-W26) | E2E, Unit |
| 7 | Names are text on screen | the two STO tests; CB `wraps every name rendered as JSX text in bdi`; TB `renders the category of a line in TransactionCategory.tsx alone, as two elements in bdi`; TM `keep the server order, ... isolate each name` | E2E, Unit |
| 7 | Keyboard and axe | keyboard create, rename, move, delete: CAT `create, rename, move and delete by keyboard alone`; the same test adds a sub-category by keyboard; assign and remove: TRX `assign and remove a category by keyboard alone`; axe: AXE (11 category states, 4 transaction states) | E2E |

### What the screens add (G1, the seven scenarios G2 carries)

| Story | Scenario | Test(s) | Lane |
| --- | --- | --- | --- |
| Screens | Stale choice: add, "Bills" deleted | TRX `a stale choice in the add form, "Bills" was deleted: ...`; TM `add: "Bills" was deleted` | E2E, Unit |
| Screens | Stale choice: edit, "Bills" deleted | TRX `a stale choice in the edit form, "Bills" was deleted: ...`; TM `edit: "Bills" was deleted` | E2E, Unit |
| Screens | Stale choice: edit, "Electricity" deleted | TRX `a stale choice in the edit form, "Electricity" was deleted: ...`; TM `edit: "Electricity" was deleted` | E2E, Unit |
| Screens | Stale choice: edit, "Electricity" moved to "Transport" | TRX `a stale choice in the edit form, "Electricity" was moved to "Transport": ...`; TM `edit: "Electricity" was moved to "Transport"` | E2E, Unit |
| Screens | A line with an id the list does not hold | TRX `a line with a category the list does not hold: one more read and no third`, `a line with a sub-category ...`; TM `drops an id the list does not hold, ...`; once, not once per line: TRX `two lines with unknown ids cause one more read, not one per line` | E2E, Unit |
| Screens | The category list cannot be read | TRX `with no list: lines say so, an edit sends the stored choice back and an add sends none (M461-04 b)`; TM `says not available, never uncategorised, ...` | E2E, Unit |
| Screens | The entry was deleted before a page action | CAT `rename of a deleted entry: ...`, `move of ...`, `add a sub-category of ...`, `delete of ...` | E2E |
| Screens | Each refusal has its own message | CAT, the eleven `...: its message next to the field, what was typed stays, no read` tests; CM `puts the four field refusals next to the field and nothing else` | E2E, Unit |
| Screens | Limits come from the server | CAT `the limits come from the server: of 7`; CB `has no numeric literal beyond 0 and 1 on a line that mentions a limit or a used count` | E2E, Unit |
| Screens | Move with nowhere to go | CAT `with no other category the move form says so, offers Cancel only and sends nothing` | E2E |

### Required tests (G3 and the G2 "Enforced by" rules)

| Required by | Required test | Test(s) | Lane |
| --- | --- | --- | --- |
| G3 M461-01 a | Names in `bdi` or `isolatedText`, none in an attribute, `autoComplete="off"` | CB `wraps every name ... in bdi`, `builds every option from a name through isolatedText`, `puts no name in an attribute, ...`, `gives every input autoComplete off`; TB `builds every option from an account or category name through isolatedText`, `puts no name in an attribute in the category files (M461-01 a)` | Unit |
| G3 M461-01 b | No `useNavigate`, `<Navigate`, `navigate(`, `state=` | CB `has no ...` (each word); TB `has no %s in the category files (M461-01 b)` | Unit |
| G3 M461-01 c | Canaries absent after every action of D8; no `img` | STO `category names are text, ...` (create, rename, move and delete of a category; add, rename and delete of a sub-category; both dialogs), `category names on a line and in the controls are text ...` | E2E |
| G3 M461-01 d | `pagehide` leaves no name, sends no delete | CAT `an open delete dialog holds no name after pagehide, and no delete is sent`, `a delete outcome in the status region holds no name after pagehide` | E2E |
| G3 M461-02 a | One call site per delete, bound id, native modal | CB `calls deleteCategory once, ...`, `calls deleteSubcategory once, ...`, `keeps the confirm header in the client alone`, `is a native modal with focus on Cancel and no autofocus` | Unit |
| G3 M461-02 b | Same name, other parent | CAT `deleting removes exactly the confirmed "Water", ...` | E2E |
| G3 M461-02 c | One request; Cancel, Escape, backdrop none | CAT `a double click and two Enter presses send one DELETE; ...` | E2E |
| G3 M461-02 d | Confirm header on the two deletes only | CAT `the seven writes: ...`; API `%s sends the fixed method and path, ... no confirm header` | E2E, Unit |
| G3 M461-02 e | `deleteSummary` | CM `takes the name, the parent and the count ...`, `names two sub-categories in the plural and none with no clause` | Unit |
| G3 M461-03 a | Two callers of `listCategories`, one `refreshCategories` | TB `reads the list from the two pages only, and defines refreshCategories once (M461-03 a)` | Unit |
| G3 M461-03 b | Read counts on the transactions page | TRX `a line with a ... : one more read and no third`, `a 429 of the list: ...`, `a 500 of the list: ...`, `"Show more" bringing such a line reads exactly once more`, the four `a stale choice in ...` tests | E2E |
| G3 M461-03 c | One list read per write outcome, none for a field refusal | CAT `the seven writes: ...`, the refusal tests, `a 401 / 429 / 500 shows its alert in the form and reads the list once`, the four `... of a deleted entry` tests; 403: `a rename answered 403 shows the alert, ...` (two list reads); a failed delete: `a delete answered 500 keeps the dialog, reads the list once and sends nothing again` | E2E |
| G2 D5; G3 T461-03 | A failed delete is said in the dialog, which stays; nothing is sent again; 401 offers sign-in | CAT `a delete answered 500 keeps the dialog, ...`, `a delete answered 401 shows the sign-in prompt in the dialog`. 403 and 429 take the same `writeFailureView` call in the dialog; their texts are tested on the forms (`a rename answered 403 ...`, `a 429 shows its alert in the form ...`) | E2E |
| G3 M461-03 d | `hasMissing` | TM `hasMissing (M461-03 d)` | Unit |
| G3 M461-04 a | `correctChoice`, `lineChoice` | TM `correctChoice and heldChoice`, `lineChoice` | Unit |
| G3 M461-04 b | List unavailable: edit keeps, add sends none | TRX `with no list: ...` | E2E |
| G3 M461-04 c | Double failure | TRX `the double failure in the add form: ...`, `... edit form: ...` | E2E |
| G3 M461-04 d | Adjustment: no control, the five keys only | TRX `a balance adjustment has no category control ...` | E2E |
| G3 M461-05 a | A bad id sends nothing | API `makes no request at all for the id "%s" (M461-05 a)` | Unit |
| G3 M461-05 b | Parsers fail closed | API `the category parsers fail closed (M461-05 b)` | Unit |
| G3 M461-05 c | An answer about another entry is `failed` | API `refuses %s as the answer (M461-05 c)` | Unit |
| G3 M461-05 d | Fixed path and method; `X-XSRF-TOKEN` | API `%s sends the fixed method and path, ...`, `%s sends the confirm header and no body, ...`; CAT `the seven writes: ...`; TRX `an add and an edit send the choice ... (M461-05 d)` | Unit, E2E |
| G3 S461-01 | The 403 path and role views | CAT `a rename answered 403 shows the alert, reads the role once and sends nothing again`, the two create-controls-only tests | E2E |
| G3 S461-02; G2 D8 rule-5 counts | "Reload latest" keeps a choice the list does not know yet | TRX `"reload latest" with a choice the held list does not hold yet (S461-02)`, `... that is still missing`, `... the held list holds`; TB `re-reads after "reload latest" only for a choice the held list does not hold (rule 5)` | E2E, Unit |
| G2 R-W41 | Categories boundary | CB `R-W41: the boundary of the categories page` (4 tests) and `the scan itself` | Unit |
| G2 R-W42 | Text stays text | CB `R-W42: text stays text on the categories page (M461-01)` | Unit |
| G2 R-W43 | No client limit | CB `has no numeric literal beyond 0 and 1 ...`; CAT `the limits come from the server: of 7` | Unit, E2E |
| G2 R-W44 | Delete is confirmed | CB `R-W44: a delete is confirmed (M461-02 a)` | Unit |
| G2 R-W45 | Transactions side | TB `R-W45 (#461): the category side of the screen`; TM (all) | Unit |
| G2 R-W46 | Client functions, mappings, parsers, codes | API `the category writes and the read (R-W46, M461-05)`, `maps 409 ledger.category_unavailable ...`; CON `names every category code the client branches on, and the limit member`; the sub-category mappings: API `maps the refusal: %s` (`add, name`, `add, in use`, `sub rename, name`, `sub rename, gone`, `sub rename, in use`) | Unit, Contract |
| G2 R-W47 | Routes, audited states, journey facts | AP `lists exactly five routes ... (R-W47)`, `gates /categories ...`, `names twenty-five distinct states ...`, `names the four states of #461`, `the audited list covers the categories page in every state`; TJ `the category leg (#461, R-W47)` | Unit |
| G2 D8 | 2 reads for a missing id; none when held | TRX `a line with a ... : one more read and no third`; `"reload latest" with a choice the held list holds` | E2E |
| G2 D8 | Nothing sent: move nowhere, Cancel and Escape, stale state | CAT `with no other category ...`, `Cancel and Escape of "..." send nothing and return focus`, `a double click ...`; TRX the stale tests | E2E |
| G2 note to G5 | Existing transactions E2E stays green with the categories stub | `stubTransactionsPage` now stubs the list (`e2e/transaction-stubs.ts`); the whole E2E run, 942/942 | E2E |
| G2 note to G5 | A moved sub-category shows the list's parent (D3 rule 3) | TM `follows a moved sub-category ...`; TRX `each kind of line: ...` (the `Moved` line) | Unit, E2E |

<!-- gate: G5 | verdict: PASS | issue: #461 -->
