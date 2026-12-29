import SwiftUI

struct RoomOption: View {
    let title:String
    let icon:String
    var count:Int?=nil
    var picked=false
    var activity=false
    let action:()->Void
    @State private var hover=false
    var body:some View{
        Button(action:action){
            HStack(spacing:activity ? 7:10){
                Image(systemName:icon).font(.system(size:activity ? 12:14,weight:.regular))
                    .frame(width:19).foregroundStyle(picked ? Color.sideAccent:Color.subtleInk)
                    .accessibilityHidden(true)
                Text(title).font(.system(size:activity ? 13:13.5,weight:picked ? .semibold:.regular))
                    .lineLimit(1).truncationMode(.tail)
                Spacer(minLength:3)
                if let n=count{
                    Text(activity ? "\(n)명 공부 중" : "\(n)명").font(.system(size:activity ? 11.5:12, weight:activity ? .medium:.regular)).foregroundStyle(Color.subtleInk).fixedSize()
                    Image(systemName:"checkmark").font(.system(size:11.5,weight:.semibold)).foregroundStyle(Color.sideAccent).opacity(picked ? 1:0).frame(width:12)
                }
            }
            .foregroundStyle(Color.ink).frame(height:activity || count==nil ? 33:37)
            .padding(.horizontal,activity ? 8:10)
            .background(hover ? Color.sideSelected : (picked ? Color.sideText.opacity(0.046):.clear),in:RoundedRectangle(cornerRadius:9))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain).onHover{hover=$0}.accessibilityAddTraits(picked ? .isSelected:[])
        .help(title)
    }
}

struct RoomPicker: View {
    @ObservedObject var friends: Friends
    let selected: StudyRoom?
    let popup: Bool
    let select: (StudyRoom?) -> Void
    let open: (RoomPage) -> Void

    var body: some View {
        VStack(alignment:.leading,spacing:1) {
            if popup {
                RoomOption(title:"전체 멤버", icon:"person.3", count:friends.studyingCount,
                           picked:selected == nil, activity:true) { select(nil) }
                rule
            } else {
                Text("스터디방").font(.system(size:12,weight:.medium)).foregroundStyle(Color.subtleInk)
                    .padding(.leading,11).padding(.top,4).padding(.bottom,3)
            }
            ScrollViewReader { reader in
                ScrollView {
                    VStack(spacing:1) {
                        ForEach(friends.rooms) { room in
                            RoomOption(title:room.name, icon:"person.2",
                                       count:popup ? FriendActivity.count(friends.members(in:room)) : room.ids.count,
                                       picked:room.id == selected?.id, activity:popup) {
                                select(room)
                            }.id(room.id)
                        }
                    }
                }
                .frame(height:max(0,CGFloat(min(5,friends.rooms.count))*(popup ? 34:38)-1))
                .scrollBounceBehavior(.basedOnSize)
                .onAppear { if let selected { reader.scrollTo(selected.id,anchor:.center) } }
            }
            if !popup {
                rule
                RoomOption(title:"스터디방 만들기", icon:"plus") { open(.create) }
                RoomOption(title:"초대 코드로 참여", icon:"arrow.right.circle") { open(.join) }
                if let room = selected {
                    rule
                    RoomOption(title:room.owner == friends.me ? "멤버 관리":"멤버 보기",
                               icon:"person.2.badge.gearshape") { open(.manage(room.id)) }
                }
            }
        }.padding(popup ? 6:7).frame(width:popup ? 223:246)
    }

    private var rule: some View {
        Divider().padding(.horizontal,7).padding(.vertical,4)
    }
}
