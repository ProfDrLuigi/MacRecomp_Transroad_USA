#import <AppKit/AppKit.h>
#import <CommonCrypto/CommonDigest.h>
#include <copyfile.h>
#include <stdio.h>
#include <sys/stat.h>

static NSString *const marker = @".pcnative-transroad-import";

static NSString *fileHash(NSURL *url) {
    NSFileHandle *file = [NSFileHandle fileHandleForReadingFromURL:url error:nil];
    if (!file) return nil;
    CC_SHA256_CTX hash;
    CC_SHA256_Init(&hash);
    for (;;) {
        @autoreleasepool {
            NSData *data = [file readDataUpToLength:1024 * 1024 error:nil];
            if (!data) { [file closeFile]; return nil; }
            if (!data.length) break;
            CC_SHA256_Update(&hash, data.bytes, (CC_LONG)data.length);
        }
    }
    [file closeFile];
    unsigned char result[CC_SHA256_DIGEST_LENGTH];
    CC_SHA256_Final(result, &hash);
    NSMutableString *hex = [NSMutableString stringWithCapacity:64];
    for (unsigned i = 0; i < sizeof(result); ++i) [hex appendFormat:@"%02x", result[i]];
    return hex;
}

static NSURL *gameFolder(NSURL *selection) {
    if ([selection.pathExtension.lowercaseString isEqualToString:@"app"])
        return [selection URLByAppendingPathComponent:@"Contents/Resources/GameData" isDirectory:YES];
    return selection;
}

static BOOL regularInput(NSURL *folder, NSString *relative) {
    struct stat status;
    NSURL *file = folder;
    for (NSString *part in relative.pathComponents) {
        file = [file URLByAppendingPathComponent:part];
        if (lstat(file.fileSystemRepresentation, &status) || S_ISLNK(status.st_mode)) return NO;
    }
    return S_ISREG(status.st_mode);
}

static NSString *checkFiles(NSURL *source, NSURL *stage, NSDictionary *files) {
    NSFileManager *fm = NSFileManager.defaultManager;
    for (NSString *relative in [files.allKeys sortedArrayUsingSelector:@selector(compare:)]) {
        @autoreleasepool {
            NSURL *input = [source URLByAppendingPathComponent:relative];
            if (!regularInput(source, relative)) return relative;
            NSURL *output = input;
            if (stage) {
                output = [stage URLByAppendingPathComponent:relative];
                if (![fm createDirectoryAtURL:output.URLByDeletingLastPathComponent
                    withIntermediateDirectories:YES attributes:nil error:nil]) return relative;
                if (copyfile(input.fileSystemRepresentation, output.fileSystemRepresentation, NULL,
                    COPYFILE_DATA | COPYFILE_CLONE | COPYFILE_EXCL)) return relative;
            }
            if (![fileHash(output) isEqualToString:files[relative]]) return relative;
        }
    }
    return nil;
}

static NSString *copyLanguages(NSURL *source, NSURL *stage, NSDictionary *files) {
    NSFileManager *fm = NSFileManager.defaultManager;
    for (NSString *name in @[
#define LANGUAGE(id, locale, title) @#id ".loca",
#include "languages.inc"
#undef LANGUAGE
    ]) {
        NSString *relative = [@"TransRoadUSA_Data/Localization" stringByAppendingPathComponent:name];
        if (files[relative]) continue;
        NSURL *input = [source URLByAppendingPathComponent:relative];
        if (![fm fileExistsAtPath:input.path]) continue;
        if (!regularInput(source, relative)) return relative;
        NSFileHandle *handle = [NSFileHandle fileHandleForReadingFromURL:input error:nil];
        NSData *header = [handle readDataUpToLength:8 error:nil];
        [handle closeFile];
        if (![header isEqualToData:[NSData dataWithBytes:"UnityFS" length:8]]) return relative;
        if (![fm copyItemAtURL:input toURL:[stage URLByAppendingPathComponent:relative] error:nil])
            return relative;
    }
    return nil;
}

NSString *prepareGame(NSURL *state, NSURL *selection, BOOL verify) {
    NSFileManager *fm = NSFileManager.defaultManager;
    NSURL *game = [state URLByAppendingPathComponent:@"GameData" isDirectory:YES];
    NSURL *manifest = [NSBundle.mainBundle URLForResource:@"inputs" withExtension:@"json"];
    NSData *data = [NSData dataWithContentsOfURL:manifest];
    NSDictionary *files = data ? [NSJSONSerialization JSONObjectWithData:data options:0 error:nil][@"files"][@"converted"] : nil;
    if (!files.count) return @"Missing import manifest";
    NSString *revision = fileHash(manifest);
    NSURL *receipt = [game URLByAppendingPathComponent:marker];
    NSString *previous = [NSString stringWithContentsOfURL:receipt encoding:NSUTF8StringEncoding error:nil];
    if (!selection) {
        if (![revision isEqualToString:previous]) return @"Import required";
        return verify ? checkFiles(game, nil, files) : nil;
    }
    NSURL *source = gameFolder(selection);
    if ([source.URLByResolvingSymlinksInPath.path isEqualToString:game.URLByResolvingSymlinksInPath.path])
        return @"Choose a separate source folder";
    BOOL existing = [fm fileExistsAtPath:game.path];
    struct stat status;
    if (existing && (!previous.length || lstat(game.fileSystemRepresentation, &status) || !S_ISDIR(status.st_mode)))
        return @"Existing GameData folder is unmanaged";
    NSURL *stage = [state URLByAppendingPathComponent:[@".import-" stringByAppendingString:NSUUID.UUID.UUIDString]];
    if (![fm createDirectoryAtURL:stage withIntermediateDirectories:NO attributes:nil error:nil])
        return @"Could not open staging folder";
    NSString *failure = checkFiles(source, stage, files);
    if (!failure) failure = copyLanguages(source, stage, files);
    if (!failure && ![revision writeToURL:[stage URLByAppendingPathComponent:marker] atomically:YES
                                encoding:NSUTF8StringEncoding error:nil]) failure = @"Import receipt";
    if (!failure) {
        int result = existing ? renamex_np(stage.fileSystemRepresentation, game.fileSystemRepresentation, RENAME_SWAP)
                              : renamex_np(stage.fileSystemRepresentation, game.fileSystemRepresentation, RENAME_EXCL);
        if (result) failure = @"Could not install GameData";
    }
    if (existing || failure) [fm removeItemAtURL:stage error:nil];
    return failure;
}
