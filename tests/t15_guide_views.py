# t15 (docs/DESIGN.md Phase 7): the guide (H1, H2), views that follow the part's up axis (F1, P15), section renders (F2), intent notes
# (C10, P16), and the housekeeping items that can be seen from outside (I2's dimension names, I3's close_scratch).
# - H1: every sw_guide topic answers, starting "sw_guide <topic>:"; the list names them all. H2: the instructions name
#   sw_guide modeling-rules and sw_inspect outline; sw_exec's description names the library and the guide topics; sw_inspect's names
#   the outline section.
# - F1: a part started Z up (Part.Start(up: "z"), block 60 x 40 on the Front Plane, 20 deep along +Z): the default front view has
#   model +Z up the picture and is 2 wide to 1 tall (Y 40 by Z 20); asked for Y up it has +Y up and is 1.5 wide (X 60 by Y 40).
# - F2: a section on the Right Plane is reported, and the part is unchanged after it.
# - F2 again on another plane: a section removed after one render is not mistaken for the user's own.
# - I2: the host checks read code only (await in a string or a comment passes; await( in code is refused).
# - C10: Ft.Note on the block shows in the outline; a second note is refused unless replace is true (the same text passes); it survives
#   a save, close and reopen.
# - I2: sw_set_dimensions reads bw@Block sketch@t15_block.SLDPRT (and .Part) as the part's own bw@Block sketch, so the link check
#   sees that parameter bw drives it: refused, then set through the parameter with follow_link.
# - I3: close_scratch without names lists and closes nothing; with the name of a new scratch part it closes it; a saved part is refused.
# - Two open documents with one title (a part saved as dup\t15_block): the bare title is refused with both paths, the full path closes
#   that file only (ISldWorks.CloseDoc by path, 2026-12-12); activate by path brings that file to the front; restore and deliver
#   refuse before closing anything, since SOLIDWORKS cannot reopen a file while another document has its title.
# Scratch part in <work_dir>\tests, created by this test and closed at the end.
import ntpath

import host
from host import work

BLOCK = ntpath.join(work("tests"), "t15_block.SLDPRT")
DUP = ntpath.join(work("tests", "dup"), "t15_block.SLDPRT")
DELIVER = host.SHARE + r"projects\_sw-mcp-tests\t15_block.SLDPRT"

TOPICS = ["iterate", "adopt", "outline", "modeling-rules", "sheet-metal", "sketch", "parameters", "features", "pick", "checks",
          "api-quirks", "recipes"]

BUILD = r"""
Part.Start(up: "z");
Par.Set("bw", 60, note: "block width, along X"); Par.Set("bd", 40, note: "block depth, along Y"); Par.Set("bh", 20, note: "block height, along Z (up)");
SkSketch s = Sk.Begin("Front Plane", "Block sketch").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 60, 40); s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "bw", 60).Bind("bw"); s.Length(r.Left, "bd", 40).Bind("bd");
s.Close();
Ft.Extrude("Block", "Block sketch", Ft.Blind("bh"));
Ft.Note("Block", "20 mm keeps the strap clear");
"""

STEPS = [
    ("sw_session", {"action": "close", "name": BLOCK, "discard": True}),   # leftovers from an earlier run, if any
    ("sw_session", {"action": "close", "name": DUP, "discard": True}),
    # ---------------------------------------------------------------- H1, H2
    ("sw_guide", {}),
] + [x for t in TOPICS for x in [("expect", "  " + t)]] + [
    ("instructions", None),
    ("expect", "sw_guide modeling-rules"),
    ("expect", "sw_inspect outline"),
    ("tools", None),
    ("expect", "use the modeling library compiled into every script"),
    ("expect", "Before the first build read sw_guide modeling-rules; sw_guide sketch, parameters, features, pick, checks and recipes"),
    ("expect", "outline (a part in a few lines"),
] + [x for t in TOPICS for x in [("sw_guide", {"topic": t}), ("expect_error", False), ("expect", "sw_guide " + t + ":")]] + [
    ("sw_guide", {"topic": "no-such-topic"}),
    ("expect_error", True),
    ("expect", "Topics: iterate, adopt, outline, modeling-rules, sheet-metal, sketch, parameters, features, pick, checks, api-quirks, recipes"),
    # ---------------------------------------------------------------- F1 on a Z-up part, C10
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": BLOCK, "overwrite": True}),
    ("sw_exec", {"code": BUILD, "render": False}),
    ("expect_error", False),
    ("expect", "Note on 'Block': \"20 mm keeps the strap clear\"."),
    ("sw_session", {"action": "save"}),
    ("sw_render", {"views": ["front"]}),
    ("expect", "Views with Z up, from coordinate system 'Print'."),
    ("expect_re", r"front \[up \+Z, right \+Y\]: [0-9.]+% of the picture is model, (1\.9[5-9]|2|2\.0[0-5]) wide : 1 tall"),
    ("expect_not", "changed"),
    ("sw_render", {"views": ["front", "top"], "up": "y"}),
    ("expect", "Views with Y up (asked)."),
    ("expect_re", r"front \[up \+Y, right \+X\]: [0-9.]+% of the picture is model, 1\.(4[6-9]|5|5[0-4]) wide : 1 tall"),
    ("expect_re", r"top \[up -Z, right \+X\]"),
    ("sw_render", {"views": ["iso"], "up": "x"}),
    ("expect_error", True),
    ("expect", "up must be \"y\" or \"z\""),
    # ---------------------------------------------------------------- F2
    ("sw_render", {"views": ["iso"], "section": {"plane": "right", "offset": 5}}),
    ("expect_error", False),
    ("expect", "Section on 'Right Plane' at 5 mm (a display section for these pictures only; removed afterwards)."),
    ("sw_render", {"views": ["front"], "section": {"plane": "top", "offset": 10, "reverse": True}}),
    ("expect", "Section on 'Top Plane' at 10 mm, other side kept (a display section for these pictures only; removed afterwards)."),
    ("expect_not", "already shows a section view"),
    ("sw_render", {"section": {"plane": "Block sketch"}}),
    ("expect_error", True),
    ("expect", "'Block sketch' is a ProfileFeature, not a plane"),
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect", "60 x 40 x 20 mm"),
    # ---------------------------------------------------------------- I2: the host checks read code, not text in strings or comments
    ("sw_exec", {"code": "print(\"we await the strap width\"); // a Thread( in a comment", "render": False}),
    ("expect_error", False),
    ("expect", "we await the strap width"),
    # await compiles only in an async method, so it is in members; await( with no space was missed before.
    ("sw_exec", {"code": "print(1);", "members": "static async System.Threading.Tasks.Task Later() { await(System.Threading.Tasks.Task.Yield()); }",
                 "render": False}),
    ("expect_error", True),
    ("expect", "REFUSED: the script would run inside SOLIDWORKS (in-process host) and contains members line 1: static async"),
    # ---------------------------------------------------------------- C10
    ("sw_inspect", {"sections": ["outline"]}),
    ("expect", "note: \"20 mm keeps the strap clear\""),
    ("sw_exec", {"code": "Ft.Note(\"Block\", \"22 mm keeps the strap clear\");", "render": False}),
    ("expect_error", True),
    ("expect", "'Block' already has a note: \"20 mm keeps the strap clear\" (it may be the user's); pass replace: true to replace it"),
    ("sw_exec", {"code": "Ft.Note(\"Block\", \"20 mm keeps the strap clear\");", "render": False}),
    ("expect_error", False),
    ("expect", "Note on 'Block' unchanged"),
    ("sw_exec", {"code": "Ft.Note(\"Block\", \"22 mm keeps the strap clear\", replace: true);", "render": False}),
    ("expect_error", False),
    ("expect", "Note on 'Block' replaced: \"22 mm keeps the strap clear\" (was \"20 mm keeps the strap clear\")."),
    ("sw_exec", {"code": "Ft.Note(\"No such feature\", \"x\");", "render": False}),
    ("expect_error", True),
    ("expect", "Ft.Note: no feature named 'No such feature'"),
    ("sw_session", {"action": "save"}),
    ("sw_session", {"action": "close", "name": BLOCK}),
    ("sw_session", {"action": "open", "path": BLOCK}),
    ("sw_inspect", {"sections": ["outline"]}),
    ("expect", "note: \"22 mm keeps the strap clear\""),
    ("expect_not", "20 mm keeps"),
    # ---------------------------------------------------------------- I2: a file-style dimension name
    # bw@Block sketch is bound to parameter bw: the long name is read as the part's own and the link check sees the equation.
    ("sw_set_dimensions", {"values": {"bw@Block sketch@t15_block.SLDPRT": 62}}),
    ("expect_error", True),
    ("expect", "'bw@Block sketch@t15_block.SLDPRT' is read as bw@Block sketch, the part's own name for it."),
    ("expect", "REFUSED: bw@Block sketch is driven by parameter \"bw\""),
    ("sw_set_dimensions", {"values": {"bw@Block sketch@t15_block.Part": 62}, "follow_link": True}),
    ("expect_error", False),
    ("expect", "'bw@Block sketch@t15_block.Part' is read as bw@Block sketch"),
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect", "62 x 40 x 20 mm"),
    # ---------------------------------------------------------------- I3
    ("sw_session", {"action": "new", "kind": "part"}),
    ("capture", ("scratch", r"New part from [^:]+: (Part\d+)")),
    ("sw_session", {"action": "close_scratch"}),
    ("expect_error", False),
    ("expect", "  {scratch}: no changes"),
    ("expect", "Nothing was closed: close_scratch closes only the parts named in names"),
    ("sw_session", {"action": "close_scratch", "names": ["t15_block"]}),
    ("expect_error", True),
    ("expect", "t15_block: not a never-saved scratch part this server made (it has a file)"),
    ("sw_session", {"action": "close_scratch", "names": ["{scratch}"]}),
    ("expect_error", False),
    ("expect", "Closed {scratch} without saving."),
    # ---------------------------------------------------------------- one title, two files: close by full path
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": DUP, "overwrite": True}),
    ("expect_error", False),
    ("sw_session", {"action": "activate", "name": BLOCK}),
    ("expect_error", False),
    ("expect", "(by path: " + BLOCK + ")"),
    ("expect", "62 x 40 x 20 mm"),
    ("sw_session", {"action": "restore"}),
    ("expect_error", True),
    ("expect", DUP + " is also open with the title 't15_block'"),
    ("expect", "Nothing was restored."),
    ("sw_session", {"action": "deliver", "path": DELIVER}),
    ("expect_error", True),
    ("expect", "another open part is named t15_block (" + DUP + ")"),
    ("expect", "Nothing was copied."),
    ("sw_session", {"action": "activate", "name": DUP}),
    ("expect_error", False),
    ("expect", "(by path: " + DUP + ")"),
    ("expect", "bodies: 0 solid"),
    ("sw_session", {"action": "close", "name": "t15_block"}),
    ("expect_error", True),
    ("expect", "2 open documents are titled 't15_block': "),
    ("expect", "Give the full path of the one you mean."),
    ("sw_session", {"action": "close", "name": DUP}),
    ("expect_error", False),
    ("expect", "Closed t15_block (" + DUP + ", by its path: 2 open documents had that title; the other stays open)."),
    ("sw_session", {"action": "list"}),
    ("expect", BLOCK),
    ("expect_not", DUP),
    ("sw_session", {"action": "close", "name": BLOCK, "discard": True}),
    ("expect_error", False),
]

# Without an engineering share (share_root) this test has nothing to run: it skips, and says so.
if not host.need_share("t15 (it delivers its block to the engineering share)"):
    STEPS = []
