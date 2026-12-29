#import <Foundation/Foundation.h>
#import <Sparkle/Sparkle.h>

// Do not run a cycle or contact GitHub. Exercise Sparkle's own startup checks
// with the release bundle's exact Info.plist before it can be packaged.
int main(int argc, const char *argv[]) {
    @autoreleasepool {
        if (argc != 2) return 2;
        NSBundle *host = [NSBundle bundleWithPath:[NSString stringWithUTF8String:argv[1]]];
        if (![host.bundleIdentifier isEqual:@"local.studymeter"]) return 3;
        for (NSString *key in @[@"SURequireSignedFeed", @"SURequireFeedBundleIdentifier",
            @"SUVerifyUpdateBeforeExtraction", @"SUEnableAutomaticChecks", @"SUAutomaticallyUpdate"]) {
            if (![[host objectForInfoDictionaryKey:key] boolValue]) {
                fprintf(stderr,"Invalid updater setting: %s\n", key.UTF8String);
                return 4;
            }
        }
        SPUStandardUserDriver *driver = [[SPUStandardUserDriver alloc] initWithHostBundle:host delegate:nil];
        SPUUpdater *updater = [[SPUUpdater alloc] initWithHostBundle:host applicationBundle:host userDriver:driver delegate:nil];
        NSError *error = nil;
        if (![updater startUpdater:&error]) {
            fprintf(stderr,"Updater startup failed: %s\n", error.description.UTF8String);
            return 5;
        }
        puts("Sparkle startup checks passed");
    }
    return 0;
}
