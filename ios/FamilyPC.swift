import SwiftUI
import Charts
import Foundation

struct Home: Decodable {
    let name: String
    let enforce, fresh, applied: Bool
    let revision: Int
    let children: [Child]
    let health: [String:String]?
}
struct Child: Decodable, Identifiable {
    struct Reading: Decodable { let state: String; let app: String?; let companion: Bool }
    struct Decision: Decodable { let remaining, budget: Int; let reason: String }
    struct Day: Decodable { let date: String; let seconds: Int }
    struct Wish: Decodable, Identifiable {
        let id, kind, target, status: String
        let reminders: Int
        var label: String {
            switch kind {
            case "time": "15 more minutes"
            case "usb": "15 minutes of storage access"
            case "app": "Remove limit on " + target
            case "site": "Approve " + target
            default: "Adult installation of " + target
            }
        }
    }
    let id, name, firstDay, webMode: String
    let used: Int
    let paused, storageBlocked: Bool
    let reading: Reading?
    let decision: Decision
    let sites, blockedSites: [String]
    let apps: [String:Int]
    let activity: [AppTime]
    let days: [Day]
    let requests: [Wish]
    let school, weekend: Schedule
}
struct Schedule: Codable { var minutes: Int; var start, end: String }
struct AppTime: Decodable { let app: String; let seconds: Int }
struct Report: Decodable { let date: String; let apps: [AppTime]; let hours: [Int] }
func duration(_ seconds: Int) -> String {
    let minutes = (seconds + 59) / 60
    return minutes < 60 ? "\(minutes)m" : "\(minutes/60)h \(minutes%60)m"
}

struct ClientError: LocalizedError {
    let message: String
    var errorDescription: String? { message }
}

@MainActor final class Parent: ObservableObject {
    @Published var home: Home?
    @Published var error = ""
    @Published var busy = false
    @Published var selected = ""
    @Published var report: Report?
    @Published var host = UserDefaults.standard.string(forKey:"address") ?? ""
    private let session: URLSession = {
        let config = URLSessionConfiguration.default
        config.urlCache = nil
        config.timeoutIntervalForRequest = 8
        config.requestCachePolicy = .reloadIgnoringLocalCacheData
        return URLSession(configuration:config)
    }()
    var child: Child? { home?.children.first(where: { $0.id == selected }) }
    private var origin: String { "https://\(host):8443" }
    private func send(_ path: String, _ body: [String:Any]? = nil) async throws -> Data {
        let parts = host.split(separator:".").compactMap { UInt8($0) }
        guard parts.count == 4, parts.map({String($0)}).joined(separator:".") == host,
              parts[0] == 10 || parts[0] == 192 && parts[1] == 168 || parts[0] == 172 && (16...31).contains(parts[1]),
              let url = URL(string:origin+"/api/"+path) else { throw ClientError(message:"Use the private IPv4 address on the PC.") }
        var request = URLRequest(url:url)
        request.setValue("1",forHTTPHeaderField:"X-Family-PC")
        if let body {
            request.httpMethod = "POST"
            request.setValue(origin,forHTTPHeaderField:"Origin")
            request.setValue("application/json",forHTTPHeaderField:"Content-Type")
            request.httpBody = try JSONSerialization.data(withJSONObject:body)
        }
        let (data,response) = try await session.data(for:request)
        guard let http = response as? HTTPURLResponse else { throw URLError(.badServerResponse) }
        if http.statusCode == 401 {
            home = nil
            report = nil
            throw ClientError(message:"Pair this device with a fresh code from Family PC.")
        }
        if http.statusCode == 409 { throw ClientError(message:"Rules changed. Refresh and review them.") }
        guard (200..<300).contains(http.statusCode) else { throw ClientError(message:"Could not save. Check the values or retry later.") }
        return data
    }
    private func display(_ next: Home) {
        home = next
        if child == nil { selected = next.children.first(where:{$0.reading?.state=="active"})?.id ?? next.children.first?.id ?? "" }
    }
    func refresh(code: String? = nil) async {
        guard !busy, !host.isEmpty else { return }
        busy = true
        defer { busy = false }
        do {
            if let code { _ = try await send("pair",["code":code.filter(\.isNumber)]) }
            display(try JSONDecoder().decode(Home.self,from:try await send("home")))
            UserDefaults.standard.set(host,forKey:"address")
            error = ""
        } catch { self.error = error.localizedDescription }
    }
    func change(_ action: String, _ fields: [String:Any] = [:]) {
        guard !busy, let h = home, let c = child else { return }
        var body = fields
        body["action"] = action
        body["revision"] = h.revision
        busy = true
        Task {
            defer { busy = false }
            do {
                display(try JSONDecoder().decode(Home.self,from:try await send("children/"+c.id,body)))
                error = ""
            } catch { self.error = error.localizedDescription }
        }
    }
    func history(_ id: String,_ date: Date) async {
        report = nil
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier:"en_US_POSIX")
        formatter.dateFormat = "yyyy-MM-dd"
        do {
            let result = try JSONDecoder().decode(Report.self,from:try await send("history/"+id+"?date="+formatter.string(from:date)))
            if !Task.isCancelled && id == selected { report = result }
        } catch { if !Task.isCancelled { self.error = error.localizedDescription } }
    }
}
struct PairView: View {
    @ObservedObject var parent: Parent
    @State private var code = ""
    var body: some View {
        Form {
            Section("Home network") {
                TextField("PC address",text:$parent.host).keyboardType(.decimalPad)
                SecureField("12-digit code",text:$code).keyboardType(.numberPad)
                Button("Pair iPhone") {
                    let ticket = code
                    code = ""
                    Task { await parent.refresh(code:ticket) }
                }.disabled(code.count != 12 || parent.busy)
            }
            Text("Trust the verified PC certificate first. Use the address and one-time code shown by the administrator.")
        }.disabled(parent.busy)
    }
}
struct Today: View {
    @ObservedObject var parent: Parent
    let child: Child
    var body: some View {
        List {
            Section(child.reading?.app ?? child.reading?.state ?? "No fresh reading") {
                Text(duration(child.used)+" used").font(.largeTitle.bold())
                ProgressView(value:min(Double(child.used),Double(child.decision.budget*60)),total:Double(max(1,child.decision.budget*60)))
                Text(duration(child.decision.remaining)+" left · "+child.decision.reason)
                Button(child.paused ? "Resume" : "Pause") { parent.change("pause",["paused":!child.paused]) }
                Menu("Add time") {
                    ForEach([15,30,60],id:\.self) { m in
                        Button("\(m) minutes") { parent.change("bonus",["minutes":m]) }
                    }
                    Button("Remove extra time") { parent.change("resetBonus") }
                }
            }
            ForEach(child.requests.filter { $0.status=="pending" }) { wish in
                Section("Request · \(wish.reminders) reminders") {
                    Text(wish.label)
                    Button("Approve") { parent.change("approve",["requestId":wish.id]) }
                    Button("Decline",role:.destructive) { parent.change("decline",["requestId":wish.id]) }
                }
            }
            Section("Minutes this week") {
                Chart(child.days,id:\.date) { day in
                    BarMark(x:.value("Date",String(day.date.suffix(5))),y:.value("Minutes",day.seconds/60))
                }.frame(height:145)
            }
            Section("Apps today") {
                ForEach(child.activity,id:\.app) { a in
                    LabeledContent(a.app.isEmpty ? "Unattributed" : a.app,value:duration(a.seconds))
                }
            }
        }.refreshable { await parent.refresh() }
    }
}
struct Rules: View {
    @ObservedObject var parent: Parent
    let child: Child
    @State private var site = ""
    @State private var app = ""
    @State private var minutes = 30
    @State private var editing = false
    var body: some View {
        Form {
            Section("Time limits") {
                Text("Weekdays · \(child.school.minutes)m · \(child.school.start)–\(child.school.end)")
                Text("Weekends · \(child.weekend.minutes)m · \(child.weekend.start)–\(child.weekend.end)")
                Button("Edit schedule") { editing = true }
            }
            Section("Websites") {
                Text(child.webMode == "approved" ? "Approved only" : "Allow except blocked")
                Menu("Change browsing mode") {
                    Button("Approved only") { parent.change("webMode",["mode":"approved"]) }
                    Button("Allow except blocked") { parent.change("webMode",["mode":"blocked"]) }
                }
                TextField("Domain",text:$site).textInputAutocapitalization(.never).autocorrectionDisabled().keyboardType(.URL)
                Button("Approve site") { parent.change("addSite",["site":site]) }.disabled(site.isEmpty)
                Button("Block site") { parent.change("blockSite",["site":site]) }.disabled(site.isEmpty)
                ForEach(child.sites,id:\.self) { s in
                    LabeledContent(s,value:"Approved").swipeActions { Button("Remove",role:.destructive) { parent.change("removeSite",["site":s]) } }
                }
                ForEach(child.blockedSites,id:\.self) { s in
                    LabeledContent(s,value:"Blocked").swipeActions { Button("Remove",role:.destructive) { parent.change("unblockSite",["site":s]) } }
                }
            }
            Section("App limits") {
                TextField("Program name",text:$app).textInputAutocapitalization(.never).autocorrectionDisabled()
                Stepper(minutes == 0 ? "Blocked" : "\(minutes) minutes",value:$minutes,in:0...1440,step:5)
                Button("Save limit") { parent.change("app",["app":app,"minutes":minutes]) }.disabled(app.isEmpty)
                ForEach(child.apps.keys.sorted(),id:\.self) { key in
                    LabeledContent(key,value:"\(child.apps[key] ?? 0)m").swipeActions { Button("Allow") { parent.change("app",["app":key]) } }
                }
            }
            Section("Removable storage") {
                Button(child.storageBlocked ? "Allow storage" : "Block storage") { parent.change("usb",["paused":!child.storageBlocked]) }
                Button("Allow 15 minutes") { parent.change("usb",["minutes":15]) }
            }
        }.sheet(isPresented:$editing) { ScheduleEditor(parent:parent,school:child.school,weekend:child.weekend) }
    }
}
struct ScheduleEditor: View {
    @ObservedObject var parent: Parent
    @State var school: Schedule
    @State var weekend: Schedule
    @Environment(\.dismiss) var dismiss
    func plan(_ title: String,_ p: Binding<Schedule>) -> some View {
        Section(title) {
            Stepper("\(p.wrappedValue.minutes) minutes",value:p.minutes,in:0...1440,step:5)
            TextField("Start HH:mm",text:p.start)
            TextField("End HH:mm",text:p.end)
        }
    }
    var body: some View {
        Form {
            plan("Weekdays",$school)
            plan("Weekends",$weekend)
            Button("Save") {
                func values(_ p: Schedule) -> [String:Any] { ["minutes":p.minutes,"start":p.start,"end":p.end] }
                parent.change("schedule",["school":values(school),"weekend":values(weekend)])
                dismiss()
            }
            Button("Cancel") { dismiss() }
        }
    }
}
struct HistoryView: View {
    @ObservedObject var parent: Parent
    let child: Child
    @State private var date = Date()
    var body: some View {
        List {
            DatePicker("Activity date",selection:$date,in:...Date(),displayedComponents:.date)
            if let report = parent.report {
                Section(report.date) {
                    Chart(report.hours.indices,id:\.self) { hour in
                        BarMark(x:.value("Hour",hour),y:.value("Minutes",report.hours[hour]/60))
                    }.frame(height:160)
                    ForEach(report.apps,id:\.app) { a in
                        LabeledContent(a.app.isEmpty ? "Unattributed" : a.app,value:duration(a.seconds))
                    }
                }
            }
            Section("Recent requests") {
                ForEach(child.requests) { wish in LabeledContent(wish.label,value:wish.status) }
            }
        }.task(id:date) { await parent.history(child.id,date) }
    }
}

@main struct FamilyPCApp: App {
    @StateObject private var parent = Parent()
    @Environment(\.scenePhase) private var phase
    var body: some Scene {
        WindowGroup {
            NavigationStack {
                VStack(spacing:4) {
                    if !parent.error.isEmpty {
                        Text(parent.error).font(.callout).foregroundStyle(.red).padding(8)
                        Button("Reconnect") { Task { await parent.refresh() } }
                    }
                    if let home=parent.home, let child=parent.child {
                        Picker("Profile",selection:$parent.selected) {
                            ForEach(home.children) { c in Text(c.name).tag(c.id) }
                        }.pickerStyle(.menu)
                        if !home.enforce { Text("Preview · controls are off").foregroundStyle(.orange) }
                        if !home.fresh || !home.applied { Text("Waiting for Windows").foregroundStyle(.orange) }
                        TabView {
                            Today(parent:parent,child:child).tabItem { Label("Today",systemImage:"house") }
                            HistoryView(parent:parent,child:child).id(child.id).tabItem { Label("History",systemImage:"chart.bar") }
                            Rules(parent:parent,child:child).id(child.id).tabItem { Label("Rules",systemImage:"slider.horizontal.3") }
                            List((home.health ?? [:]).keys.sorted(),id:\.self) { key in
                                LabeledContent(key,value:home.health?[key] ?? "")
                            }.tabItem { Label("PC health",systemImage:"desktopcomputer") }
                        }.disabled(!parent.error.isEmpty)
                    } else { PairView(parent:parent) }
                }.navigationTitle("Family PC").navigationBarTitleDisplayMode(.inline)
            }.tint(Color(red:0.10,green:0.39,blue:0.34))
            .task(id:phase) {
                guard phase == .active else { parent.report=nil; return }
                await parent.refresh()
                while !Task.isCancelled {
                    do { try await Task.sleep(for:.seconds(15)) } catch { break }
                    if parent.home != nil { await parent.refresh() }
                }
            }
        }
    }
}
