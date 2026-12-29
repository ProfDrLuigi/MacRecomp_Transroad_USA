#import <CommonCrypto/CommonDigest.h>

static BOOL verifiedLanguage(NSData *data, const char *expected) {
    if (!data) return NO;
    unsigned char hash[CC_SHA256_DIGEST_LENGTH];
    CC_SHA256(data.bytes, (CC_LONG)data.length, hash);
    for (NSUInteger i = 0; i < sizeof(hash); ++i) {
        if (expected[i * 2] != "0123456789abcdef"[hash[i] >> 4] ||
            expected[i * 2 + 1] != "0123456789abcdef"[hash[i] & 15]) return NO;
    }
    return YES;
}

static NSURL *installLanguages(NSURL *state) {
    NSURL *directory = [state URLByAppendingPathComponent:@"users/wintomac/AppData/Local/TransRoad/Localization"];
    if (![NSFileManager.defaultManager createDirectoryAtURL:directory
        withIntermediateDirectories:YES attributes:nil error:nil]) return nil;
    NSURL *archive = [NSBundle.mainBundle URLForResource:@"work" withExtension:@"zip"];
    NSData *pack = nil;
    // The build validates the names, offsets and digests of the stored ZIP entries.
    const struct { NSString *name; NSRange range; const char *sha; } entries[] = {
#define PACK(name, offset, length, sha) { @name, {offset, length}, sha },
#include "packs.inc"
#undef PACK
    };
    for (NSUInteger i = 0; i < sizeof(entries) / sizeof(entries[0]); ++i) {
        NSURL *target = [directory URLByAppendingPathComponent:entries[i].name];
        if (verifiedLanguage([NSData dataWithContentsOfURL:target], entries[i].sha)) continue;
        if (!pack) pack = [NSData dataWithContentsOfURL:archive];
        if (NSMaxRange(entries[i].range) > pack.length) return nil;
        NSData *bytes = [pack subdataWithRange:entries[i].range];
        if (!verifiedLanguage(bytes, entries[i].sha) ||
            ![bytes writeToURL:target options:NSDataWritingAtomic error:nil]) return nil;
    }
    return directory;
}
