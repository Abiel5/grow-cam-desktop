using System.Text;
using GrowCam.Cli;

// UTF-8 without a byte order mark, so that redirected CSV and JSON are clean.
Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
return Cli.Run(args, Console.Out, Console.Error);
