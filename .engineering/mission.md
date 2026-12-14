# Mission

Ahjo.Vulkan gives the Ahjo game engine Vulkan bindings and a wrapper on .NET that allocate nothing per frame and stay Native AOT clean, shipped as NuGet packages under one version. Where the wrapper cannot report or produce something correctly, it refuses instead of returning wrong data. Typical .NET safety is not a goal where it costs frame time.
