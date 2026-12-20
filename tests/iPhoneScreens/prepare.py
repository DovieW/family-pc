"""Bind the actual client views to local data in the test-only target."""
import base64
import pathlib

root = pathlib.Path(__file__).resolve().parents[2]
out = pathlib.Path(__file__).parent / "Tests/InterfacesTests"
source = (root / "ios/FamilyPC.swift").read_text()
# The snapshot host uses the app's NavigationStack without WindowGroup or
# its polling task. No request goes to the network during view rendering.
app = source[source.index("@main struct FamilyPCApp:"):]
stack = app[app.index("            NavigationStack {"):app.index("            .task(id:phase)")]
stack = stack.replace("TabView {", "TabView(selection: .constant(tab)) {")
for i, icon in enumerate(["house","chart.bar","slider.horizontal.3","desktopcomputer"]):
    needle = 'systemImage:"' + icon + '") }'
    assert stack.count(needle) == 1, needle
    stack = stack.replace(needle, needle + ".tag(" + str(i) + ")")
source = source[:source.index("@main struct FamilyPCApp:")]
source = source[:source.index("    fileprivate func send")] + """
    fileprivate func send(_ path: String, _ body: [String:Any]? = nil) async throws -> Data {
        throw URLError(.notConnectedToInternet)
    }
""" + source[source.index("    private func display"):]
source = source.replace(".task(id:date) { await parent.history(child.id,date) }","")
source = source.replace("@State private var pauseAlert = false",
                        'private var testAction = ""\n    @State private var pauseAlert = false')
source = source.replace(".task { await receive() }", """
        .onAppear {
            DispatchQueue.main.asyncAfter(deadline: .now()+0.15) {
                if testAction == "pause" { pauseAlert=true }
                if testAction == "rules" { sheet=true }
            }
        }
""")
image = base64.b64encode((root / "docs/preview/child.png").read_bytes()).decode()
source = source.replace("@State private var frame: UIImage?", '@State private var frame: UIImage? = UIImage(data: Data(base64Encoded:"' + image + '")!)')
source = source.replace('var note = "Connecting to the PC…"','var note = "Live · No recording"')
source += """
// Start individual screen-sharing states with fictional frames only.
extension LiveDisplay {
    init(fixture: Parent, profile: Child, state: String) {
        parent = fixture
        child = profile
        if state == "waiting" {
            _frame = State(initialValue: nil)
            _note = State(initialValue: "Waiting for permission on the PC…")
        }
        testAction=state
        if state=="detail" {
            _quality = State(initialValue:"detail")
            _scale = State(initialValue:2.0)
        }
    }
}
struct PreviewRoot: View {
    @ObservedObject var parent: Parent
    let tab: Int
    var body: some View {
""" + stack + """
    }
}
"""
(out / "ClientViews.swift").write_text(source)
