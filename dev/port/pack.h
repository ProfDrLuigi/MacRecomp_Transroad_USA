#import <CommonCrypto/CommonDigest.h>
#include "pack_info.h"

static BOOL verifiedData(NSData *data, const char *expected) {
    if (!data) return NO;
    unsigned char hash[CC_SHA256_DIGEST_LENGTH];
    CC_SHA256(data.bytes, (CC_LONG)data.length, hash);
    for (NSUInteger i = 0; i < sizeof(hash); ++i) {
        if (expected[i * 2] != "0123456789abcdef"[hash[i] >> 4] ||
            expected[i * 2 + 1] != "0123456789abcdef"[hash[i] & 15]) return NO;
    }
    return YES;
}

// Both builds embed the download metadata and byte ranges of the verified ZIP.
struct LanguageEntry { NSString *name; NSRange range; const char *sha; };
static const struct LanguageEntry entries[] = {
#define PACK(name, offset, length, sha) { @name, {offset, length}, sha },
#include "packs.inc"
#undef PACK
};

static NSData *downloadLanguages(void) {
    NSURL *url = [NSURL URLWithString:@"https://raw.githubusercontent.com" @PACK_PATH];
    NSURLSessionConfiguration *config = NSURLSessionConfiguration.ephemeralSessionConfiguration;
    config.timeoutIntervalForRequest = 15;
    config.timeoutIntervalForResource = 40;
    config.requestCachePolicy = NSURLRequestReloadIgnoringLocalCacheData;
    NSURLSession *session = [NSURLSession sessionWithConfiguration:config];
    dispatch_semaphore_t done = dispatch_semaphore_create(0);
    __block NSData *archive;
    NSURLSessionDataTask *task = [session dataTaskWithURL:url completionHandler:
        ^(NSData *data, NSURLResponse *response, NSError *error) {
            if (!error && [response isKindOfClass:NSHTTPURLResponse.class] &&
                [(NSHTTPURLResponse *)response statusCode] == 200 && data.length == PACK_SIZE &&
                verifiedData(data, PACK_SHA256)) archive = data;
            dispatch_semaphore_signal(done);
        }];
    [task resume];
    if (dispatch_semaphore_wait(done, dispatch_time(DISPATCH_TIME_NOW, 45 * NSEC_PER_SEC))) {
        [session invalidateAndCancel];
        return nil;
    }
    [session finishTasksAndInvalidate];
    return archive;
}

static NSURL *installLanguages(NSURL *state) {
    NSURL *directory = [state URLByAppendingPathComponent:@"users/wintomac/AppData/Local/TransRoad/Localization"];
    if (![NSFileManager.defaultManager createDirectoryAtURL:directory
        withIntermediateDirectories:YES attributes:nil error:nil]) return nil;
    NSURL *receipt = [directory URLByAppendingPathComponent:@".github-work.sha256"];
    NSString *revision = [NSString stringWithContentsOfURL:receipt encoding:NSUTF8StringEncoding error:nil];
    BOOL installed = [revision isEqualToString:@PACK_SHA256];
    NSData *archive = nil;
    for (NSUInteger i = 0; i < sizeof(entries) / sizeof(entries[0]); ++i) {
        NSURL *target = [directory URLByAppendingPathComponent:entries[i].name];
        if (installed && verifiedData([NSData dataWithContentsOfURL:target], entries[i].sha)) continue;
        if (!archive) archive = downloadLanguages();
        if (!archive || NSMaxRange(entries[i].range) > archive.length) return nil;
        NSData *bytes = [archive subdataWithRange:entries[i].range];
        if (!verifiedData(bytes, entries[i].sha) ||
            ![bytes writeToURL:target options:NSDataWritingAtomic error:nil]) return nil;
    }
    if (!installed && ![@PACK_SHA256 writeToURL:receipt atomically:YES encoding:NSUTF8StringEncoding error:nil])
        return nil;
    return directory;
}
