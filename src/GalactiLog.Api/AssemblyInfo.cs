using System.Runtime.CompilerServices;

// Lets GalactiLog.Api.Tests drive the rate-limit window counters and the host and origin rules
// directly, on a clock it controls, instead of only through a few hundred real requests.
[assembly: InternalsVisibleTo("GalactiLog.Api.Tests")]
