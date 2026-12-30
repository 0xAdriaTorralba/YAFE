// Native side of YAFE.Export.IosVideoWriter: an H.264 file (.mp4) from RGBA frames, with the encoder of the system
// (AVAssetWriter). One video at a time. The C# side calls these functions only in the iOS player, on the main thread.
#import <AVFoundation/AVFoundation.h>
#import <Accelerate/Accelerate.h>
#import <CoreVideo/CoreVideo.h>

static AVAssetWriter* yafeWriter;
static AVAssetWriterInput* yafeInput;
static AVAssetWriterInputPixelBufferAdaptor* yafeAdaptor;
static int yafeWidth, yafeHeight, yafeFps, yafeFrame;
// 0 no video, 1 writing, 2 closing the file, 3 complete, 4 failed
static volatile int yafeState = 0;
static NSString* yafeVideoError;

static void YAFEVideoFail(NSString* why) {
    yafeVideoError = why != nil ? why : @"unknown error";
    yafeState = 4;
}

static void YAFEVideoClear(void) {
    yafeWriter = nil;
    yafeInput = nil;
    yafeAdaptor = nil;
}

extern "C" bool YAFE_Video_Begin(const char* path, int width, int height, int fps, int bitsPerSecond) {
    if (yafeState == 1 || yafeState == 2 || path == NULL) return false;
    YAFEVideoClear();
    yafeVideoError = nil;
    NSURL* url = [NSURL fileURLWithPath:[NSString stringWithUTF8String:path]];
    [[NSFileManager defaultManager] removeItemAtURL:url error:nil];   // AVAssetWriter does not write over a file
    NSError* error = nil;
    AVAssetWriter* writer = [[AVAssetWriter alloc] initWithURL:url fileType:AVFileTypeMPEG4 error:&error];
    if (writer == nil) { YAFEVideoFail(error.localizedDescription); return false; }
    NSDictionary* settings = @{
        AVVideoCodecKey: AVVideoCodecTypeH264,
        AVVideoWidthKey: @(width),
        AVVideoHeightKey: @(height),
        AVVideoColorPropertiesKey: @{
            AVVideoColorPrimariesKey: AVVideoColorPrimaries_ITU_R_709_2,
            AVVideoTransferFunctionKey: AVVideoTransferFunction_ITU_R_709_2,
            AVVideoYCbCrMatrixKey: AVVideoYCbCrMatrix_ITU_R_709_2
        },
        AVVideoCompressionPropertiesKey: @{
            AVVideoAverageBitRateKey: @(bitsPerSecond),
            AVVideoProfileLevelKey: AVVideoProfileLevelH264HighAutoLevel,
            AVVideoExpectedSourceFrameRateKey: @(fps),
            AVVideoMaxKeyFrameIntervalKey: @(fps)
        }
    };
    if (![writer canApplyOutputSettings:settings forMediaType:AVMediaTypeVideo]) { YAFEVideoFail(@"this device cannot make a video of this size"); return false; }
    AVAssetWriterInput* input = [[AVAssetWriterInput alloc] initWithMediaType:AVMediaTypeVideo outputSettings:settings];
    input.expectsMediaDataInRealTime = NO;
    NSDictionary* pixels = @{
        (NSString*)kCVPixelBufferPixelFormatTypeKey: @(kCVPixelFormatType_32BGRA),
        (NSString*)kCVPixelBufferWidthKey: @(width),
        (NSString*)kCVPixelBufferHeightKey: @(height)
    };
    AVAssetWriterInputPixelBufferAdaptor* adaptor =
        [[AVAssetWriterInputPixelBufferAdaptor alloc] initWithAssetWriterInput:input sourcePixelBufferAttributes:pixels];
    if (![writer canAddInput:input]) { YAFEVideoFail(@"this device cannot make a video of this size"); return false; }
    [writer addInput:input];
    if (![writer startWriting]) { YAFEVideoFail(writer.error.localizedDescription); return false; }
    [writer startSessionAtSourceTime:kCMTimeZero];
    yafeWriter = writer;
    yafeInput = input;
    yafeAdaptor = adaptor;
    yafeWidth = width;
    yafeHeight = height;
    yafeFps = fps;
    yafeFrame = 0;
    yafeState = 1;
    return true;
}

// The encoder has room for a frame. A writer that has failed (the app was in the background, the disk is full) says so here.
extern "C" bool YAFE_Video_Ready(void) {
    if (yafeState != 1) return false;
    if (yafeWriter.status == AVAssetWriterStatusFailed) { YAFEVideoFail(yafeWriter.error.localizedDescription); return false; }
    return yafeInput.readyForMoreMediaData;
}

// rgba: width x height x 4 bytes, the first row at the bottom.
extern "C" bool YAFE_Video_Add(const void* rgba) {
    if (yafeState != 1 || rgba == NULL) return false;
    CVPixelBufferRef buffer = NULL;
    if (yafeAdaptor.pixelBufferPool == NULL || CVPixelBufferPoolCreatePixelBuffer(NULL, yafeAdaptor.pixelBufferPool, &buffer) != kCVReturnSuccess) {
        YAFEVideoFail(@"no memory for a frame");
        return false;
    }
    CVPixelBufferLockBaseAddress(buffer, 0);
    vImage_Buffer to = { CVPixelBufferGetBaseAddress(buffer), (vImagePixelCount)yafeHeight, (vImagePixelCount)yafeWidth, CVPixelBufferGetBytesPerRow(buffer) };
    vImage_Buffer from = { (void*)rgba, (vImagePixelCount)yafeHeight, (vImagePixelCount)yafeWidth, (size_t)yafeWidth * 4 };
    const uint8_t order[4] = { 2, 1, 0, 3 };   // RGBA to BGRA
    // The reflection needs two buffers; the order of the channels can change in place.
    vImage_Error bad = vImageVerticalReflect_ARGB8888(&from, &to, kvImageNoFlags);
    if (bad == kvImageNoError) bad = vImagePermuteChannels_ARGB8888(&to, &to, order, kvImageNoFlags);
    CVPixelBufferUnlockBaseAddress(buffer, 0);
    BOOL ok = bad == kvImageNoError && [yafeAdaptor appendPixelBuffer:buffer withPresentationTime:CMTimeMake(yafeFrame, yafeFps)];
    CVPixelBufferRelease(buffer);
    if (!ok) { YAFEVideoFail(yafeWriter.error != nil ? yafeWriter.error.localizedDescription : @"a frame was refused"); return false; }
    yafeFrame++;
    return true;
}

extern "C" void YAFE_Video_Finish(void) {
    if (yafeState != 1) return;
    // The writer can have failed after the last frame (the app was in the background, the disk is full).
    if (yafeWriter.status != AVAssetWriterStatusWriting) { YAFEVideoFail(yafeWriter.error.localizedDescription); return; }
    yafeState = 2;
    AVAssetWriter* writer = yafeWriter;
    [yafeInput markAsFinished];
    [writer endSessionAtSourceTime:CMTimeMake(yafeFrame, yafeFps)];
    [writer finishWritingWithCompletionHandler:^{
        dispatch_async(dispatch_get_main_queue(), ^{
            if (yafeWriter != writer) return;   // cancelled
            if (writer.status == AVAssetWriterStatusCompleted) yafeState = 3;
            else YAFEVideoFail(writer.error.localizedDescription);
            YAFEVideoClear();
        });
    }];
}

extern "C" int YAFE_Video_State(void) { return yafeState; }

// Il2cpp frees the string.
extern "C" char* YAFE_Video_Error(void) { return yafeVideoError != nil ? strdup(yafeVideoError.UTF8String) : NULL; }

// Stops the writer; AVAssetWriter deletes the file.
extern "C" void YAFE_Video_Cancel(void) {
    if (yafeWriter != nil && yafeWriter.status == AVAssetWriterStatusWriting) [yafeWriter cancelWriting];
    YAFEVideoClear();
    yafeState = 0;
}
