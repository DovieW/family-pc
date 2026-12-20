import XCTest
import UIKit
import SwiftUI

final class InterfaceChecks: XCTestCase {
    @MainActor
    func testScreens() async throws {
        let dest = URL(fileURLWithPath:#filePath).deletingLastPathComponent().appendingPathComponent("screens")
        try FileManager.default.createDirectory(at:dest,withIntermediateDirectories:true)
        let parent = Parent()
        let hadAnimations=UIView.areAnimationsEnabled
        UIView.setAnimationsEnabled(false)
        defer { UIView.setAnimationsEnabled(hadAnimations) }
        parent.host = ""
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier:"en_US_POSIX")
        formatter.dateFormat = "yyyy-MM-dd"
        let days = [38,62,27,0,73,52,44].enumerated().map { index,minutes in
            Child.Day(date:formatter.string(from:Calendar.current.date(byAdding:.day,value:index-6,to:Date())!),seconds:minutes*60)
        }
        let activity = [AppTime(app:"msedge",seconds:1320),AppTime(app:"winword",seconds:660),AppTime(app:"mspaint",seconds:660)]
        func profile(_ paused:Bool, sharing:Bool = false) -> Child {
            Child(id:paused || sharing ? "noah":"mia",name:paused || sharing ? "Noah":"Mia",firstDay:days[0].date,webMode:"approved",
                  shareMode:"signin",used:paused ? 1080:2640,paused:paused,storageBlocked:true,
                  reading:.init(state:paused ? "locked":"active",app:paused ? nil:"msedge",companion:true,shareReady:!paused),
                  decision:.init(remaining:paused ? 4320:2760,budget:90,reason:paused ? "paused":"available"),
                  sites:["khanacademy.org","scratch.mit.edu","typing.com"],blockedSites:["games.example"],
                  apps:["mspaint":30],activity:paused ? [AppTime(app:"winword",seconds:1080)]:activity,
                  days:days,requests:paused ?
                    [.init(id:"1",kind:"site",target:"science.example",status:"pending",reminders:1)] :
                    [.init(id:"2",kind:"time",target:"",status:"approved",reminders:0)],
                  school:Schedule(minutes:90,start:"07:00",end:"19:30"),
                  weekend:Schedule(minutes:120,start:"08:00",end:"20:00"))
        }
        let mia=profile(false), noah=profile(true)
        let home=Home(name:"Family PC",enforce:true,fresh:true,applied:true,revision:1,children:[mia,noah],
                      health:["Family PC":"v0.2.0","AC power":"Sleep and hibernation disabled on AC",
                              "Child dashboard":"Set to start on child sign-in","Codex CLI":"Check · Codex is not running",
                              "Automatic updates":"Up to date","Family PC worker":"Running · Automatic",
                              "OpenSSH":"Running · Automatic","Tailscale service":"Running · Automatic",
                              "Free disk space":"118 GB","Windows sign-in":"Manual desktop sign-in"])
        var hours = [Int](repeating:0,count:24)
        hours[10]=660; hours[12]=660; hours[15]=1320
        parent.report = Report(date:days.last!.date,apps:activity,hours:hours)
        // A hostless test has no compositor to draw system background blur.
        // Use UIKit's standard opaque system background during rendering.
        let appearance=UITabBarAppearance()
        appearance.configureWithOpaqueBackground()
        UITabBar.appearance().standardAppearance=appearance
        UITabBar.appearance().scrollEdgeAppearance=appearance
        UITabBar.appearance().unselectedItemTintColor = .secondaryLabel
        var windows=[UIWindow]()
        defer { for win in windows { win.isHidden=true; win.rootViewController=nil } }
        @MainActor func snap<V:View>(_ name:String,_ content:V, dark:Bool=false, scroll:Bool=false,wide:Bool=false) async throws {
            let host = UIHostingController(rootView:content.environment(\.scenePhase,.active))
            let window = UIWindow(frame:CGRect(x:0,y:0,width:wide ? 852:393,height:wide ? 393:852))
            window.overrideUserInterfaceStyle = dark ? .dark : .light
            window.rootViewController = host
            windows.append(window)
            window.makeKeyAndVisible()
            host.beginAppearanceTransition(true,animated:false)
            host.view.setNeedsLayout()
            host.view.layoutIfNeeded()
            host.endAppearanceTransition()
            try await Task.sleep(for:.milliseconds(950))
            @MainActor func take(_ file:String,view:UIView?=nil) throws {
                window.layoutIfNeeded()
                let surface = view ?? window
                surface.setNeedsLayout()
                surface.layoutIfNeeded()
                let bounds=surface.bounds
                print("VIEW surface \(file) \(bounds) hidden=\(surface.isHidden) alpha=\(surface.alpha)")
                guard bounds.width>=50 && bounds.height>=35 else { return }
                let f = UIGraphicsImageRendererFormat()
                f.scale=2
                f.opaque=view == nil
                let renderer=UIGraphicsImageRenderer(bounds:bounds,format:f)
                let image = renderer.image { context in surface.layer.render(in:context.cgContext) }
                let png = try XCTUnwrap(image.pngData())
                try png.write(to:dest.appendingPathComponent(file+".png"))
                print("VIEW \(file) \(image.size) \(png.count) bytes. Presented \(String(describing:host.presentedViewController))")
            }
            try take(name)
            if let presented=host.presentedViewController {
                // In the hostless runner the system creates a controller but
                // supplies no presentation container or width. Give the real
                // controller a detached test window to complete its layout.
                let detached = UIViewController()
                let overlay = UIWindow(frame:window.bounds)
                overlay.overrideUserInterfaceStyle = .dark
                overlay.rootViewController = detached
                overlay.makeKeyAndVisible()
                detached.view.backgroundColor = .systemGroupedBackground
                let pane = presented.view!
                detached.view.addSubview(pane)
                let alert = name.hasSuffix("-pause")
                pane.translatesAutoresizingMaskIntoConstraints = true
                pane.frame = alert ? CGRect(x:36,y:320,width:321,height:210) : window.bounds
                presented.beginAppearanceTransition(true,animated:false)
                pane.setNeedsLayout()
                pane.layoutIfNeeded()
                presented.endAppearanceTransition()
                try await Task.sleep(for:.milliseconds(750))
                try take(name+"-pane",view:overlay)
                defer { overlay.isHidden=true; overlay.rootViewController=nil }
                print("VIEW modal \(name): \(presented.view.frame), container \(String(describing:presented.presentationController?.containerView?.frame))")
                try take(name+"-sheet",view:presented.view)
                if let stage=presented.presentationController?.containerView {
                    try take(name+"-container",view:stage)
                }
                if let surface=presented.view.window, surface !== window {
                    try take(name+"-overlay",view:surface)
                }
            }
            if scroll {
                @MainActor func scrollers(_ v:UIView) -> [UIScrollView] {
                    var views=[UIScrollView]()
                    if let scroller=v as? UIScrollView,scroller.window != nil,
                       scroller.bounds.width>250,scroller.contentSize.height>scroller.bounds.height+5 {
                        views.append(scroller)
                    }
                    for sub in v.subviews { views.append(contentsOf:scrollers(sub)) }
                    return views
                }
                if let list=scrollers(host.view).max(by:{$0.contentSize.height<$1.contentSize.height}) {
                    let end = list.contentSize.height - list.bounds.height + list.adjustedContentInset.bottom
                    list.setContentOffset(CGPoint(x:0,y:end),animated:false)
                    try await Task.sleep(for:.milliseconds(400))
                    try take(name+"-lower")
                }
            }
            host.dismiss(animated:false)
            window.isHidden=true
            window.rootViewController=nil
        }
        try await snap("ios-pair",PreviewRoot(parent:parent,tab:0))
        parent.home=home
        parent.selected=mia.id
        try await snap("ios-today",PreviewRoot(parent:parent,tab:0),scroll:true)
        try await snap("ios-history",PreviewRoot(parent:parent,tab:1))
        try await snap("ios-rules",PreviewRoot(parent:parent,tab:2),scroll:true)
        try await snap("ios-health",PreviewRoot(parent:parent,tab:3))
        try await snap("ios-schedule",ScheduleEditor(parent:parent,school:mia.school,weekend:mia.weekend))
        try await snap("ios-dark",PreviewRoot(parent:parent,tab:0),dark:true)
        parent.selected=noah.id
        try await snap("ios-requests",PreviewRoot(parent:parent,tab:0))
        parent.home=Home(name:"Family PC",enforce:false,fresh:false,applied:false,revision:2,
                         children:[mia,noah],health:[:])
        parent.selected=mia.id
        try await snap("ios-stale",PreviewRoot(parent:parent,tab:0))
        let activeNoah=profile(false,sharing:true)
        parent.home=Home(name:"Family PC",enforce:true,fresh:true,applied:true,revision:3,
                         children:[activeNoah],health:[:])
        parent.selected=activeNoah.id
        try await snap("ios-live",LiveDisplay(parent:parent,child:activeNoah),dark:true)
        try await snap("ios-landscape",LiveDisplay(parent:parent,child:activeNoah),dark:true,wide:true)
        for view in ["waiting","rules","pause","detail"] {
            try await snap("ios-live-"+view,LiveDisplay(fixture:parent,profile:activeNoah,state:view),dark:true)
        }
        parent.home=nil
        parent.error="Pair this device with a fresh code from Family PC."
        try await snap("ios-reconnect",PreviewRoot(parent:parent,tab:0))
    }
}
