using MioStudio.Core;

AppContext.SetData("MioStudio.Profile", Path.GetFullPath(".tools/fixtures/profile-" + Guid.NewGuid().ToString("N")));
if (args is ["--motion"])
{
    MotionCompare.Export();
    return;
}
if (args.Length != 0) throw new ArgumentException("Usage: StudioTour [--motion]");
TourFixture.Ensure();
var loaded = ProjectStore.Load(TourFixture.FileName);
if (loaded is not { Duration: 11, HasAudio: true, Zooms.Length: 2, Captions.Length: 4,
        Pointer.Assets.Length: 3, Pointer.Samples.Length: 1321, Cursor.FilterChanges: true })
    throw new InvalidDataException("Unexpected synthetic tour fixture.");
Console.WriteLine($"PASS synthetic Studio Tour, {loaded.Duration}s, {loaded.Zooms.Length} camera moves, {loaded.Pointer.Samples.Length} pointer samples");
