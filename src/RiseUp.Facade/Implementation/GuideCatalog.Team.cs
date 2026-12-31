namespace RiseUp.Facade.Assistance;

internal static partial class GuideCatalog
{
    // A team member works inside the conversations the startup owner assigns. Everything else belongs to the owner's account.
    private static IEnumerable<GuideTopic> Team()
    {
        yield return new("messages", "messages|message|inbox|conversation|chat|meeting|মেসেজ|বার্তা|মিটিং",
            "Open Messages and select a conversation to read it or reply. Meetings inside it shows the agreed times, and you can add a confirmed one to your calendar. Only the founder or the investor can propose or accept a time.",
            "Messages-এ একটি কথোপকথন খুলে পড়ুন বা উত্তর দিন। ভেতরের Meetings-এ ঠিক হওয়া সময় দেখা যায়, নিশ্চিত মিটিং ক্যালেন্ডারে যোগ করতে পারবেন। সময় প্রস্তাব বা গ্রহণ করতে পারেন শুধু প্রতিষ্ঠাতা বা বিনিয়োগকারী।",
            new GuideLink("Messages", "/conversations"));
        yield return new("team-access", "assigned conversations|assigned groups|group access|conversation missing|no conversations|গ্রুপ দেখতে|cannot see any|can t see|missing from my list|before i joined|earlier messages|khali|ager message|আগের বার্তা|দেখতে পাচ্ছি না|chat dekhte|কোন চ্যাট|কোনো চ্যাট|group ta|onno group|নতুন গ্রুপ|nothing in my messages",
            "You see only the conversations your startup owner assigned to you, including their earlier messages. If one is missing or the list is empty, ask the owner to add you from Team accounts.",
            "স্টার্টআপের মালিক আপনাকে যেসব কথোপকথনে যোগ করেছেন শুধু সেগুলোই দেখতে পাবেন, আগের বার্তাসহ। কোনোটি না থাকলে বা তালিকা খালি হলে মালিককে Team accounts থেকে আপনাকে যোগ করতে বলুন।",
            new GuideLink("Messages", "/conversations"));
        yield return new("team-owner", "send a pitch|send pitch|pitch studio|wallet|credits|credit|funding|dashboard|delete my account|close my account|add member|add a team member|requests|post|পিচ|ক্রেডিট|ফান্ডিং|ওয়ালেট|পোস্ট|অ্যাকাউন্ট মুছে|সদস্য যোগ|add someone|publish|allowed to|অ্যাকাউন্ট বন্ধ|অ্যাকাউন্ট কীভাবে বন্ধ|account bondho",
            "That is handled from the startup owner’s account. Team members can read and reply in assigned conversations, but cannot send pitches, publish posts, buy credits, open Funding, manage the team or delete the account. Ask the owner to do it.",
            "এই কাজ স্টার্টআপের মালিকের অ্যাকাউন্ট থেকে করতে হয়। দলের সদস্যরা নির্ধারিত কথোপকথন পড়তে ও উত্তর দিতে পারেন। তবে পিচ পাঠানো, পোস্ট করা, ক্রেডিট কেনা, Funding খোলা, দল পরিচালনা বা অ্যাকাউন্ট মুছে ফেলা যায় না। মালিককে বলুন।");
        yield return new("team-listing", "public listing|team listing|listing|show my name|hide my profile|public profile|startup page|লিস্টিং|নাম দেখাতে|naam add|public korte|amar naam",
            "Open Edit profile and find Public team listing. Choose Approve my listing to appear on the startup’s page, or Withdraw listing approval to stay private. The owner must also select you, and a co-founder needs a verified identity.",
            "Edit profile খুলে Public team listing অংশে যান। স্টার্টআপের পেজে থাকতে Approve my listing আর না থাকতে Withdraw listing approval চাপুন। মালিককেও আপনাকে বেছে নিতে হবে, আর সহপ্রতিষ্ঠাতা হলে পরিচয় যাচাই লাগবে।",
            new GuideLink("Edit profile", "/me/edit"));
        yield return new("team-mute", "mute|block|report|spam|abuse|harass|bothering me|birokto|ব্লক|রিপোর্ট|বিরক্ত|silence|mute kora|notification bondho|নোটিফিকেশন বন্ধ|sound|notification off|খারাপ ভাষা|buzzes|চ্যাটের নোটিফিকেশন",
            "In Messages, open the conversation, then Profile, contact and chat controls and choose Mute to silence it. Use Report beside a message to tell the moderators. Only the startup owner can block the other side.",
            "Messages-এ কথোপকথনটি খুলে Profile, contact and chat controls থেকে Mute চাপুন। মডারেটরকে জানাতে বার্তার পাশে Report চাপুন। অন্য পক্ষকে ব্লক করতে পারেন শুধু স্টার্টআপের মালিক।",
            new("Messages", "/conversations"), new("Community guidelines", "/legal/guidelines"));
    }
}
