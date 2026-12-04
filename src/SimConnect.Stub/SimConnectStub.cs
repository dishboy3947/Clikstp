// A stand-in for the MSFS SDK's Microsoft.FlightSimulator.SimConnect.dll: the same types and members CLIKSTP uses,
// doing nothing. It lets CLIKSTP build where the SDK can't be installed (macOS, Linux), for X-Plane only. It's
// used automatically when ClikstpMsfs is false (see Directory.Build.props), and never shipped with MSFS support.
// The app doesn't start its MSFS connection in such a build (ControllerService).
using System;
using System.Threading;
namespace Microsoft.FlightSimulator.SimConnect
{
    public enum SIMCONNECT_EXCEPTION : uint { NONE = 0 }
    public enum SIMCONNECT_DATATYPE { FLOAT64, INT32, STRING256 }
    public enum SIMCONNECT_PERIOD { NEVER, ONCE, VISUAL_FRAME, SIM_FRAME, SECOND }
    public enum SIMCONNECT_DATA_REQUEST_FLAG { DEFAULT, CHANGED, TAGGED }
    public enum SIMCONNECT_EVENT_FLAG { GROUPID_IS_PRIORITY }
    public class SIMCONNECT_RECV { }
    public class SIMCONNECT_RECV_OPEN : SIMCONNECT_RECV { public string szApplicationName; }
    public class SIMCONNECT_RECV_EXCEPTION : SIMCONNECT_RECV { public uint dwException, dwSendID, dwIndex; }
    public class SIMCONNECT_RECV_SIMOBJECT_DATA : SIMCONNECT_RECV { public uint dwRequestID; public object[] dwData; }
    public class SIMCONNECT_RECV_EVENT_FILENAME : SIMCONNECT_RECV { public string szFileName; }
    public class SIMCONNECT_RECV_SYSTEM_STATE : SIMCONNECT_RECV { public uint dwRequestID, dwInteger; public float fFloat; public string szString; }
    public struct SIMCONNECT_INPUT_EVENT_DESCRIPTOR { public string Name; public ulong Hash; public int eType; }
    public class SIMCONNECT_RECV_ENUMERATE_INPUT_EVENTS : SIMCONNECT_RECV { public object[] rgData; }

    public enum SIMCONNECT_CLIENT_DATA_PERIOD { NEVER, ONCE, VISUAL_FRAME, ON_SET, SECOND }
    public enum SIMCONNECT_CLIENT_DATA_REQUEST_FLAG { DEFAULT, CHANGED, TAGGED }
    public enum SIMCONNECT_CLIENT_DATA_SET_FLAG { DEFAULT, TAGGED }
    public class SIMCONNECT_RECV_CLIENT_DATA : SIMCONNECT_RECV_SIMOBJECT_DATA { }
    public class SIMCONNECT_RECV_SUBSCRIBE_INPUT_EVENT : SIMCONNECT_RECV { public ulong Hash; public object[] Value; }

    public class SimConnect : IDisposable
    {
        public const uint SIMCONNECT_OBJECT_ID_USER = 0;
        public const uint SIMCONNECT_UNUSED = 0xFFFFFFFF;
        public const uint SIMCONNECT_GROUP_PRIORITY_HIGHEST = 1;

        public SimConnect(string name, IntPtr hWnd, uint userEventWin32, WaitHandle handle, uint configIndex) { }
        public delegate void RecvOpenEventHandler(SimConnect sender, SIMCONNECT_RECV_OPEN data);
        public delegate void RecvQuitEventHandler(SimConnect sender, SIMCONNECT_RECV data);
        public delegate void RecvExceptionEventHandler(SimConnect sender, SIMCONNECT_RECV_EXCEPTION data);
        public delegate void RecvSimobjectDataEventHandler(SimConnect sender, SIMCONNECT_RECV_SIMOBJECT_DATA data);
        public delegate void RecvEventFilenameEventHandler(SimConnect sender, SIMCONNECT_RECV_EVENT_FILENAME data);
        public delegate void RecvEnumerateInputEventsEventHandler(SimConnect sender, SIMCONNECT_RECV_ENUMERATE_INPUT_EVENTS data);
        public delegate void RecvSubscribeInputEventEventHandler(SimConnect sender, SIMCONNECT_RECV_SUBSCRIBE_INPUT_EVENT data);
        public event RecvSubscribeInputEventEventHandler OnRecvSubscribeInputEvent;
        public void SubscribeInputEvent(ulong hash) { }
        public delegate void RecvSystemStateEventHandler(SimConnect sender, SIMCONNECT_RECV_SYSTEM_STATE data);
        public event RecvSystemStateEventHandler OnRecvSystemState;
        public void RequestSystemState(Enum requestID, string state) { }
        public event RecvOpenEventHandler OnRecvOpen;
        public event RecvQuitEventHandler OnRecvQuit;
        public event RecvExceptionEventHandler OnRecvException;
        public event RecvSimobjectDataEventHandler OnRecvSimobjectData;
        public event RecvEventFilenameEventHandler OnRecvEventFilename;
        public event RecvEnumerateInputEventsEventHandler OnRecvEnumerateInputEvents;

        public delegate void RecvClientDataEventHandler(SimConnect sender, SIMCONNECT_RECV_CLIENT_DATA data);
        public event RecvClientDataEventHandler OnRecvClientData;
        public void MapClientDataNameToID(string szClientDataName, Enum ClientDataID) { }
        public void AddToClientDataDefinition(Enum DefineID, uint dwOffset, uint dwSizeOrType, float fEpsilon, uint DatumID) { }
        public void RegisterStruct<RECV, T>(Enum dwID) { }
        public void RequestClientData(Enum ClientDataID, Enum RequestID, Enum DefineID, SIMCONNECT_CLIENT_DATA_PERIOD Period, SIMCONNECT_CLIENT_DATA_REQUEST_FLAG Flags, uint origin, uint interval, uint limit) { }
        public void SetClientData(Enum ClientDataID, Enum DefineID, SIMCONNECT_CLIENT_DATA_SET_FLAG Flags, uint dwReserved, object pDataSet) { }
        public void ReceiveMessage() { }
        public uint GetLastSentPacketID() { return 0; }
        public void Dispose() { }
        public void SubscribeToSystemEvent(Enum eventID, string systemEventName) { }
        public void AddToDataDefinition(Enum defID, string datumName, string unitsName, SIMCONNECT_DATATYPE type, float epsilon, uint datumID) { }
        public void RegisterDataDefineStruct<T>(Enum defID) { }
        public void RequestDataOnSimObject(Enum reqID, Enum defID, uint objectID, SIMCONNECT_PERIOD period, SIMCONNECT_DATA_REQUEST_FLAG flags, uint origin, uint interval, uint limit) { }
        public void TransmitClientEvent(uint objectID, Enum eventID, uint data, Enum groupID, SIMCONNECT_EVENT_FLAG flags) { }
        public void MapClientEventToSimEvent(Enum eventID, string eventName) { }
        public void AddClientEventToNotificationGroup(Enum groupID, Enum eventID, bool maskable) { }
        public void SetNotificationGroupPriority(Enum groupID, uint priority) { }
        public void EnumerateInputEvents(Enum requestID) { }
        public void SetInputEvent(ulong hash, object value) { }
    }
}
