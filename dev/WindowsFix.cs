using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Mono.Cecil;
using Mono.Cecil.Cil;

if (args.Length != 2 || Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(args[0]))) !=
    "932AD5F9D09E213EBC2D4FF72700FA8295A62159049260735FEC57991F4FD545")
    throw new InvalidDataException("Expected the pinned converted player ES2 build");
using var module = ModuleDefinition.ReadModule(args[0]);
var utility = module.GetType("ES2FileUtility");
var exists = utility.Methods.Single(m => m.Name == "Exists" && m.Parameters.Count == 1);
var store = module.GetType("ES2FileStream").Methods.Single(m => m.Name == "Store");
var call = store.Body.Instructions.Single(i => i.Operand is MethodReference method &&
    method.DeclaringType == utility && method.Name == "Delete");
if (call.Previous.Previous.Operand is not string suffix || suffix != "tmp" ||
    call.Next.OpCode != OpCodes.Leave || call.Operand is not MethodReference delete ||
    delete.Parameters.Single().ParameterType.FullName != "System.String")
    throw new InvalidDataException("Unexpected temporary file cleanup");
var il = store.Body.GetILProcessor();
// Fast mode uses a memory stream and never creates a temporary file.
// Keep cleanup for low-memory mode when its temporary file exists.
var skip = il.Create(OpCodes.Pop);
il.InsertBefore(call, il.Create(OpCodes.Dup));
il.InsertBefore(call, il.Create(OpCodes.Call, exists));
il.InsertBefore(call, il.Create(OpCodes.Brfalse, skip));
il.InsertAfter(call, skip);
il.InsertAfter(call, il.Create(OpCodes.Br, call.Next.Next));
module.Write(args[1], new WriterParameters { Timestamp = 0, DeterministicMvid = true });
