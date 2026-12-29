#import <AppKit/AppKit.h>
#import <QuartzCore/QuartzCore.h>
#import <CoreGraphics/CoreGraphics.h>
#include <sys/file.h>
#include <unistd.h>

static NSString *const gameName = @"TransRoad USA";
#if PCNATIVE_CONVERTED
static NSString *const profileName = @"TransRoad USA/Current";
#else
static NSString *const profileName = @"TransRoad USA";
#endif

#if PCNATIVE_CONVERTED
static NSArray<NSString *> *displayModes(void) {
    CGDirectDisplayID screen = CGMainDisplayID();
    NSDictionary *flags = @{(__bridge NSString *)kCGDisplayShowDuplicateLowResolutionModes: @YES};
    NSArray *modes = CFBridgingRelease(CGDisplayCopyAllDisplayModes(screen, (__bridge CFDictionaryRef)flags));
    NSMutableOrderedSet<NSString *> *sizes = [NSMutableOrderedSet orderedSet];
    for (id mode in modes) {
        CGDisplayModeRef ref = (__bridge CGDisplayModeRef)mode;
        // A Retina mode has both a logical desktop size and a backing pixel size.
        size_t width = CGDisplayModeGetWidth(ref);
        size_t height = CGDisplayModeGetHeight(ref);
        if (width && height) [sizes addObject:[NSString stringWithFormat:@"%zux%zu", width, height]];
        width = CGDisplayModeGetPixelWidth(ref);
        height = CGDisplayModeGetPixelHeight(ref);
        if (width && height) [sizes addObject:[NSString stringWithFormat:@"%zux%zu", width, height]];
    }
    if (!sizes.count) [sizes addObject:@"1920x1080"];
    // The virtual display also accepts this window size on Retina panels.
    [sizes addObject:@"1400x900"];
    return [sizes.array sortedArrayUsingComparator:^NSComparisonResult(NSString *left, NSString *right) {
        return [left compare:right options:NSNumericSearch];
    }];
}

static NSString *preferredSize(NSArray<NSString *> *modes, NSString *saved) {
    if ([modes containsObject:saved]) return saved;
    if ([modes containsObject:@"1920x1080"]) return @"1920x1080";
    return modes.lastObject;
}
#endif

static NSUInteger hostLanguage(void) {
    NSString *host = NSLocale.preferredLanguages.firstObject ?: @"en";
    NSString *code = [NSLocale componentsFromLocaleIdentifier:host][NSLocaleLanguageCode];
    NSArray<NSString *> *locales = @[
#define LANGUAGE(id, locale, title) @#locale,
#include "languages.inc"
#undef LANGUAGE
    ];
    NSUInteger index = [locales indexOfObject:code ?: @"en"];
    return index == NSNotFound ? 0 : index;
}

#define MESSAGE(key, en, de, fr, es, pl, ru, cs) \
    static NSString *const k##key[] = { @en, @de, @fr, @es, @pl, @ru, @cs };
#include "port/launcher_text.inc"
#undef MESSAGE

static NSString *localized(NSString *const *row) {
    static NSUInteger index;
    static dispatch_once_t once;
    dispatch_once(&once, ^{ index = hostLanguage(); });
    return row[index];
}

static NSString *languageTitle(NSString *name) {
    return [name isEqualToString:@"Deutsch"] && hostLanguage() == 0 ? @"German" : name;
}

#if TRANSROAD_PACKS
#import "port/pack.h"
#endif

static NSDictionary<NSString *, NSString *> *languages(NSURL *directory) {
    NSMutableDictionary *result = [NSMutableDictionary dictionary];
#define LANGUAGE(id, locale, title) \
    if ([NSFileManager.defaultManager fileExistsAtPath: \
        [directory URLByAppendingPathComponent:@#id ".loca"].path]) result[@#id] = languageTitle(@title);
#include "languages.inc"
#undef LANGUAGE
    return result;
}

static NSString *preferredLanguage(NSDictionary *available) {
    NSString *const ids[] = {
#define LANGUAGE(id, locale, title) @#id,
#include "languages.inc"
#undef LANGUAGE
    };
    NSString *idForHost = ids[hostLanguage()];
    if (available[idForHost]) return idForHost;
    if (available[@"english"]) return @"english";
    if (available[@"german"]) return @"german";
    return [available.allKeys sortedArrayUsingSelector:@selector(compare:)].firstObject;
}

static int fail(NSString *message, BOOL interactive) {
    fprintf(stderr, "%s\n", message.UTF8String);
    if (interactive) {
        NSAlert *alert = [NSAlert new];
        alert.messageText = gameName;
        alert.informativeText = message;
        [alert runModal];
    }
    return 2;
}

static NSView *panel(NSView *parent, NSRect bounds, NSColor *color, CGFloat radius) {
    NSView *view = [[NSView alloc] initWithFrame:bounds];
    view.wantsLayer = YES;
    view.layer.backgroundColor = color.CGColor;
    view.layer.cornerRadius = radius;
    [parent addSubview:view];
    return view;
}

static void label(NSView *parent, NSRect bounds, NSString *title, CGFloat size, NSColor *color) {
    NSTextField *field = [NSTextField labelWithString:title];
    field.frame = bounds;
    field.font = [NSFont systemFontOfSize:size weight:NSFontWeightSemibold];
    field.textColor = color;
    [parent addSubview:field];
}

#import "importer.h"
static NSURL *selectSource(void) {
    [NSApplication.sharedApplication setActivationPolicy:NSApplicationActivationPolicyRegular];
    [NSApp activate];
    NSOpenPanel *panel = NSOpenPanel.openPanel;
    panel.title = localized(kImport);
    panel.message = localized(kSelectApp);
    panel.canChooseDirectories = YES;
    panel.canChooseFiles = YES;
    panel.allowsMultipleSelection = NO;
    panel.treatsFilePackagesAsDirectories = NO;
    return [panel runModal] == NSModalResponseOK ? panel.URL : nil;
}

@interface Launcher : NSObject <NSWindowDelegate>
@property(nonatomic, strong) NSPopUpButton *presentation;
#if PCNATIVE_CONVERTED
@property(nonatomic, strong) NSPopUpButton *resolution;
@property(nonatomic, strong) NSButton *dispatcher;
@property(nonatomic, strong) NSArray<NSString *> *modes;
#endif
@property(nonatomic, strong) NSButton *hud;
@property(nonatomic, strong) NSPopUpButton *language;
@property(nonatomic, strong) NSDictionary *languages;
@property(nonatomic, strong) NSURL *state;
@end

@implementation Launcher
- (void)start:(id)sender { [NSApp stopModalWithCode:NSModalResponseOK]; }
- (void)quit:(id)sender { [NSApp stopModalWithCode:NSModalResponseCancel]; }
- (void)windowWillClose:(NSNotification *)notification { [self quit:nil]; }
- (void)openFiles:(id)sender { [NSWorkspace.sharedWorkspace openURL:self.state]; }

- (BOOL)show:(NSMutableDictionary *)settings {
    NSApplication *application = NSApplication.sharedApplication;
    [application setActivationPolicy:NSApplicationActivationPolicyRegular];
    NSWindow *window = [[NSWindow alloc] initWithContentRect:NSMakeRect(0,0,870,420)
        styleMask:NSWindowStyleMaskTitled | NSWindowStyleMaskClosable | NSWindowStyleMaskMiniaturizable
        backing:NSBackingStoreBuffered defer:NO];
    window.releasedWhenClosed = NO;
    window.title = gameName;
    window.delegate = self;
    window.appearance = [NSAppearance appearanceNamed:NSAppearanceNameDarkAqua];
    NSView *root = panel(nil, NSMakeRect(0,0,870,420), [NSColor colorWithSRGBRed:0.055 green:0.079 blue:0.116 alpha:1], 0);
    window.contentView = root;
    NSView *sidebar = panel(root, NSMakeRect(0,0,210,420), [NSColor colorWithSRGBRed:0.07 green:0.13 blue:0.22 alpha:1], 0);
    NSColor *accent = [NSColor colorWithSRGBRed:0.35 green:0.66 blue:0.96 alpha:1];
    NSColor *muted = [NSColor colorWithWhite:1 alpha:0.66];
    NSImage *cover = [[NSImage alloc] initWithContentsOfURL:
        [NSBundle.mainBundle URLForResource:@"Cover" withExtension:@"png"]];
    NSImageView *icon = [[NSImageView alloc] initWithFrame:cover ?
        NSMakeRect(20,230,170,170) : NSMakeRect(18,322,76,76)];
    icon.image = cover ?: NSApplication.sharedApplication.applicationIconImage;
    icon.imageScaling = NSImageScaleProportionallyUpOrDown;
    if (cover) {
        icon.wantsLayer = YES;
        icon.layer.cornerRadius = 12;
        icon.layer.masksToBounds = YES;
    }
    [sidebar addSubview:icon];
    if (!cover) {
        label(sidebar,NSMakeRect(22,278,178,32),@"TransRoad",25,NSColor.whiteColor);
        label(sidebar,NSMakeRect(22,244,178,34),@"USA",24,accent);
    }
#if PCNATIVE_CONVERTED
    if (cover) label(sidebar,NSMakeRect(22,186,178,30),gameName,18,accent);
#endif
    NSBundle *bundle = NSBundle.mainBundle;
    NSString *version = [bundle objectForInfoDictionaryKey:@"PCNativeGameVersion"];
    NSString *appVersion = [bundle objectForInfoDictionaryKey:@"CFBundleShortVersionString"];
    label(sidebar,NSMakeRect(22,42,180,18),[NSString stringWithFormat:@"%@ %@",localized(kGameVersion),version],11,muted);
    label(sidebar,NSMakeRect(22,20,180,18),[NSString stringWithFormat:@"%@ %@",localized(kAppVersion),appVersion],11,muted);

    label(root,NSMakeRect(238,354,604,39),localized(kGame),27,NSColor.whiteColor);
    NSView *card = panel(root,NSMakeRect(238,175,604,161),[NSColor colorWithSRGBRed:0.09 green:0.13 blue:0.19 alpha:1],12);
    card.layer.borderColor = [NSColor colorWithWhite:1 alpha:0.11].CGColor;
    card.layer.borderWidth = 1;
    label(card,NSMakeRect(20,113,264,22),localized(kDisplay),14,NSColor.whiteColor);
    label(card,NSMakeRect(20,65,264,22),localized(kResolution),14,NSColor.whiteColor);
    self.presentation = [[NSPopUpButton alloc] initWithFrame:NSMakeRect(313,106,269,32) pullsDown:NO];
    [self.presentation addItemsWithTitles:@[localized(kWindow),localized(kFullscreen)]];
    [self.presentation selectItemAtIndex:[settings[@"Fullscreen"] boolValue] ? 1 : 0];
    [card addSubview:self.presentation];
#if PCNATIVE_CONVERTED
    self.resolution = [[NSPopUpButton alloc] initWithFrame:NSMakeRect(313,58,269,32) pullsDown:NO];
    for (NSString *size in self.modes) {
        [self.resolution addItemWithTitle:[size stringByReplacingOccurrencesOfString:@"x" withString:@" × "]];
        self.resolution.lastItem.representedObject = size;
    }
    [self.resolution selectItemAtIndex:[self.modes indexOfObject:preferredSize(self.modes,settings[@"Resolution"])]];
    [card addSubview:self.resolution];
#else
    label(card,NSMakeRect(315,65,264,22),@"1920 × 1080",14,NSColor.whiteColor);
#endif
    label(card,NSMakeRect(20,18,264,22),localized(kLanguage),14,NSColor.whiteColor);
    self.language = [[NSPopUpButton alloc] initWithFrame:NSMakeRect(313,10,269,32) pullsDown:NO];
    NSString *automatic = preferredLanguage(self.languages);
    NSString *name = self.languages[automatic];
    [self.language addItemWithTitle:[NSString stringWithFormat:@"%@ (%@)",localized(kSystem),name]];
    self.language.lastItem.representedObject = @"auto";
    self.language.autoenablesItems = NO;
#define LANGUAGE(id, locale, title) \
    [self.language addItemWithTitle:languageTitle(@title)]; \
    self.language.lastItem.representedObject = @#id; \
    self.language.lastItem.enabled = self.languages[@#id] != nil;
#include "languages.inc"
#undef LANGUAGE
    NSInteger index = [self.language indexOfItemWithRepresentedObject:settings[@"Language"] ?: @"auto"];
    [self.language selectItemAtIndex:index > 0 && [self.language itemAtIndex:index].enabled ? index : 0];
    [card addSubview:self.language];
    self.hud = [NSButton checkboxWithTitle:localized(kHud) target:nil action:nil];
    self.hud.frame = NSMakeRect(242,146,570,24);
    self.hud.state = [settings[@"HUD"] boolValue] ? NSControlStateValueOn : NSControlStateValueOff;
    [root addSubview:self.hud];
#if PCNATIVE_CONVERTED
    self.dispatcher = [NSButton checkboxWithTitle:localized(kDispatcher) target:nil action:nil];
    self.dispatcher.frame = NSMakeRect(242,115,594,26);
    self.dispatcher.state = [settings[@"Dispatcher"] boolValue] ? NSControlStateValueOn : NSControlStateValueOff;
    [root addSubview:self.dispatcher];
    label(root,NSMakeRect(262,89,575,23),localized(kReturnLoads),13,muted);
#else
    label(root,NSMakeRect(242,125,595,22),localized(kOffline),13,muted);
#endif
    panel(root,NSMakeRect(238,77,604,1),[NSColor colorWithWhite:1 alpha:0.10],0);
    NSButton *files = [NSButton buttonWithTitle:localized(kSaves) target:self action:@selector(openFiles:)];
    files.frame = NSMakeRect(238,21,244,38);
    [root addSubview:files];
    NSButton *quit = [NSButton buttonWithTitle:localized(kQuit) target:self action:@selector(quit:)];
    quit.frame = NSMakeRect(581,21,119,38);
    quit.keyEquivalent = @"\033";
    [root addSubview:quit];
    NSButton *play = [NSButton buttonWithTitle:localized(kPlay) target:self action:@selector(start:)];
    play.bezelColor = [NSColor colorWithSRGBRed:0.13 green:0.38 blue:0.66 alpha:1];
    play.frame = NSMakeRect(712,21,130,38);
    play.keyEquivalent = @"\r";
    [root addSubview:play];
    [window center];
    [window makeKeyAndOrderFront:nil];
    [application activate];
    NSModalResponse result = [application runModalForWindow:window];
    [window orderOut:nil];
    if (result != NSModalResponseOK) return NO;
#if PCNATIVE_CONVERTED
    settings[@"Resolution"] = self.resolution.selectedItem.representedObject;
    settings[@"Dispatcher"] = @(self.dispatcher.state == NSControlStateValueOn);
#endif
    settings[@"Fullscreen"] = @(self.presentation.indexOfSelectedItem == 1);
    settings[@"HUD"] = @(self.hud.state == NSControlStateValueOn);
    settings[@"Language"] = self.language.selectedItem.representedObject;
    return YES;
}
@end

int main(int argc, char **argv) {
    @autoreleasepool {
        NSBundle *bundle = NSBundle.mainBundle;
        NSFileManager *fm = NSFileManager.defaultManager;
        NSDictionary<NSString *, NSString *> *env = NSProcessInfo.processInfo.environment;
        NSArray *args = NSProcessInfo.processInfo.arguments;
        BOOL importOnly = [args containsObject:@"--import-only"];
        BOOL interactive = !importOnly && ![args containsObject:@"--play"];
        BOOL muted = [env[@"PCNATIVE_TEST_MUTED"] isEqualToString:@"1"];
        BOOL diagnostics = [args containsObject:@"--diagnostics"];
        NSURL *state = [[fm URLsForDirectory:NSApplicationSupportDirectory inDomains:NSUserDomainMask].firstObject
                        URLByAppendingPathComponent:[@"PCNative" stringByAppendingPathComponent:profileName] isDirectory:YES];
        if (env[@"PCNATIVE_STATE_DIR"].length)
            state = [NSURL fileURLWithPath:env[@"PCNATIVE_STATE_DIR"] isDirectory:YES];
        NSURL *source = nil;
        for (NSUInteger i = 1; i < args.count; ++i) {
            NSString *arg = args[i];
            if (![arg isEqualToString:@"--import"] && ![arg isEqualToString:@"--state"]) continue;
            if (++i >= args.count || [args[i] hasPrefix:@"--"]) return fail(localized(kMissing), NO);
            NSURL *url = [NSURL fileURLWithPath:args[i]];
            if ([arg isEqualToString:@"--import"]) source = url;
            else state = url;
        }
        NSURL *saves = [state URLByAppendingPathComponent:@"users/wintomac/Documents/TransRoad/Savegames" isDirectory:YES];
        NSError *error = nil;
        if (![fm createDirectoryAtURL:saves withIntermediateDirectories:YES attributes:nil error:&error])
            return fail(error.localizedDescription,interactive);
        int lock = open([state URLByAppendingPathComponent:@"game.lock"].fileSystemRepresentation, O_CREAT | O_RDWR,0600);
        if (lock < 0 || flock(lock,LOCK_EX | LOCK_NB))
            return fail(localized(kRunning),interactive);
        if (interactive && !source && prepareGame(state,nil,NO)) {
            source = selectSource();
            if (!source) return 0;
        }
        NSString *failure = prepareGame(state,source,importOnly);
        if (failure) return fail([NSString stringWithFormat:@"%@ %@",localized(kInvalid),failure],interactive);
#if TRANSROAD_PACKS
        NSURL *directory = installLanguages(state);
        if (!directory) return fail(localized(kPackError),interactive);
#endif
        if (importOnly) return 0;
        NSURL *config = [state URLByAppendingPathComponent:@"Launcher.plist"];
        NSMutableDictionary *settings = [NSMutableDictionary dictionaryWithContentsOfURL:config] ?: [NSMutableDictionary dictionary];
#if PCNATIVE_CONVERTED
        NSArray<NSString *> *modes = displayModes();
        NSURL *gameSize = [state URLByAppendingPathComponent:@"users/wintomac/Documents/TransRoad/DisplayMode.txt"];
        NSString *selected = [NSString stringWithContentsOfURL:gameSize encoding:NSUTF8StringEncoding error:nil];
        if (selected && [modes containsObject:selected]) settings[@"Resolution"] = selected;
#else
        [settings removeObjectForKey:@"Resolution"];
#endif
        NSURL *game = [state URLByAppendingPathComponent:@"GameData" isDirectory:YES];
#if !TRANSROAD_PACKS
        NSURL *directory = [game URLByAppendingPathComponent:@"TransRoadUSA_Data/Localization"];
#endif
        NSDictionary *available = languages(directory);
        if (!available.count) return fail(localized(kNoLanguage),interactive);
        if (interactive) {
            Launcher *launcher = [Launcher new];
            launcher.languages = available;
            launcher.state = saves;
#if PCNATIVE_CONVERTED
            launcher.modes = modes;
#endif
            if (![launcher show:settings]) return 0;
            if (![settings writeToURL:config error:&error]) return fail(error.localizedDescription,YES);
        }
        BOOL fullscreen = [settings[@"Fullscreen"] boolValue];
#if PCNATIVE_CONVERTED
        NSString *size = preferredSize(modes,settings[@"Resolution"]);
        if (interactive && ![size writeToURL:gameSize atomically:YES encoding:NSUTF8StringEncoding error:&error])
            return fail(error.localizedDescription,YES);
#else
        NSString *size = @"1920x1080";
#endif
        NSArray<NSString *> *dimensions = [size componentsSeparatedByString:@"x"];
        if ([args containsObject:@"--windowed"]) fullscreen = NO;
        if ([args containsObject:@"--fullscreen"]) fullscreen = YES;
        if ([args containsObject:@"--mute"]) muted = YES;
        if ([args containsObject:@"--hud"]) settings[@"HUD"] = @YES;
        NSURL *host = [bundle.executableURL.URLByDeletingLastPathComponent URLByAppendingPathComponent:@"transroad-arm64"];
        NSURL *image = [game URLByAppendingPathComponent:@"TransRoadUSA.exe"];
        NSURL *renderer = [bundle.privateFrameworksURL URLByAppendingPathComponent:@"PCNativeDXMT.dylib"];
        if (![fm fileExistsAtPath:image.path] || ![fm isExecutableFileAtPath:host.path] || ![fm fileExistsAtPath:renderer.path])
            return fail(localized(kMissing),interactive);
        for (NSString *key in env) {
            if ([key hasPrefix:@"WINTOMAC_"] || [key hasPrefix:@"DXMT_"] || [key hasPrefix:@"Steam"] ||
                [key hasPrefix:@"STEAM_"] || [key hasPrefix:@"DYLD_"] || [key hasPrefix:@"MONO_"]) unsetenv(key.UTF8String);
        }
        NSString *language = settings[@"Language"];
        if (!language || !available[language]) language = preferredLanguage(available);
        NSMutableDictionary *options = [@{
            @"TRANSROAD_LANGUAGE":language,
#if TRANSROAD_PACKS
            @"TRANSROAD_LOCALIZATION_DIR":@"C:/users/wintomac/AppData/Local/TransRoad/Localization",
#endif
            @"WINTOMAC_ROOT":game.path, @"WINTOMAC_DLLPATH":game.path,
#if PCNATIVE_CONVERTED
            @"WINTOMAC_PROFILE_TEMP":@"1",
#endif
            @"WINTOMAC_APPNAME":gameName, @"WINTOMAC_BUNDLED_ONLY":@"1",
            @"WINTOMAC_DATA_DIR":state.path, @"WINTOMAC_REGISTRY":[state URLByAppendingPathComponent:@"user.reg"].path,
            @"WINTOMAC_JIT":@"interp-control", @"WINTOMAC_JIT_THRESHOLD":@"16",
            @"MONO_DEBUG":@"explicit-null-checks", @"WINTOMAC_IMAGE_MAP_RETRIES":@"3",
            @"WINTOMAC_DESKTOP_SIZE":size,
#if PCNATIVE_CONVERTED
            @"TRANSROAD_DISPLAY_MODES":[modes componentsJoinedByString:@","],
            @"TRANSROAD_DISPATCH":[settings[@"Dispatcher"] boolValue] ? @"1" : @"0",
#endif
            @"WINTOMAC_FORCE_WINDOWED":fullscreen ? @"0" : @"1", @"WINTOMAC_SCALE_WINDOW":@"1",
            @"PCNATIVE_DXMT_HOST":renderer.path, @"DXMT_LOG_PATH":state.path,
            @"DXMT_SHADER_CACHE_PATH":[state URLByAppendingPathComponent:@"ShaderCache"].path,
            @"DXMT_USE_DEFAULT_METAL_CACHE":@"1",
            @"MTL_HUD_ENABLED":([settings[@"HUD"] boolValue] || [env[@"MTL_HUD_ENABLED"] isEqualToString:@"1"]) ? @"1" : @"0"
        } mutableCopy];
        if (muted) {
            options[@"SDL_AUDIO_DRIVER"] = @"dummy";
            options[@"SDL_AUDIODRIVER"] = @"dummy";
            options[@"WINTOMAC_AUDIO_NULL"] = @"1";
        }
        if (diagnostics) {
            NSString *path = [state.path stringByAppendingPathComponent:@"diagnostics.XXXXXXXX"];
            char *directory = strdup(path.fileSystemRepresentation);
            if (!mkdtemp(directory)) return fail(@(strerror(errno)),interactive);
            options[@"WINTOMAC_DIAGNOSTIC_DIR"] = @(directory);
            options[@"WINTOMAC_FRAME_LOG"] = [@(directory) stringByAppendingPathComponent:@"frames.tsv"];
            free(directory);
        }
        for (NSString *key in options) setenv(key.UTF8String,[options[key] UTF8String],1);
        if (chdir(state.fileSystemRepresentation)) return fail(@(strerror(errno)),interactive);
        if (interactive) {
            NSURL *log = [state URLByAppendingPathComponent:@"Player.log"];
            if (!freopen(log.fileSystemRepresentation,"w",stdout) || dup2(STDOUT_FILENO,STDERR_FILENO) < 0)
                return fail(@(strerror(errno)),YES);
        }
        NSMutableArray *arguments = [@[@"sandbox-exec",@"-p",@"(version 1) (allow default) (deny network*)",
            host.path,image.path,@"-force-d3d11",@"-screen-fullscreen",fullscreen ? @"1" : @"0",
            @"-screen-width",dimensions[0],@"-screen-height",dimensions[1],@"-logFile",@"-"] mutableCopy];
#if PCNATIVE_CONVERTED
        [arguments addObjectsFromArray:@[@"-job-worker-count",@"2"]];
#endif
        if (muted) [arguments addObject:@"-noaudio"];
        char **execArguments = calloc(arguments.count+1,sizeof(char *));
        if (!execArguments) return fail(@(strerror(errno)),interactive);
        for (NSUInteger i=0;i<arguments.count;i++) execArguments[i] = (char *)[arguments[i] UTF8String];
        execv("/usr/bin/sandbox-exec",execArguments);
        return fail(@(strerror(errno)),interactive);
    }
}
