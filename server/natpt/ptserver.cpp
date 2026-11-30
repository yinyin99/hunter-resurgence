// Minimal RakNet NatPunchthroughServer (the plugin of RakNet's NATCompleteServer sample, nothing else), plus a snapshot file of the connected clients for the game server.
// Usage: ptserver [port=10000] [clients file]; the file defaults to $NATPT_CLIENTS, else /state/clients. One line per client: "guid ip port unix-time", rewritten (temp file, then rename) at start, at every connect and disconnect and at least every 60 s (the server treats an older file as empty).
#include "RakPeerInterface.h"
#include "RakSleep.h"
#include "MessageIdentifiers.h"
#include "NatPunchthroughServer.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>
#include <map>
#include <string>
using namespace RakNet;
struct Client { std::string ip; unsigned port; long long seen; };
static std::map<std::string, Client> clients;  // by guid
static std::string clientsFile;
static void Snapshot()
{
	std::string tmp = clientsFile + ".tmp";
	FILE *f = fopen(tmp.c_str(), "w");
	if (!f) { printf("snapshot: cannot write %s\n", tmp.c_str()); fflush(stdout); return; }
	for (std::map<std::string, Client>::const_iterator c = clients.begin(); c != clients.end(); ++c)
		fprintf(f, "%s %s %u %lld\n", c->first.c_str(), c->second.ip.c_str(), c->second.port, c->second.seen);
	bool ok = fclose(f) == 0;
#ifdef _WIN32
	remove(clientsFile.c_str());  // rename does not replace on Windows; only a local test build runs there
#endif
	if (!ok || rename(tmp.c_str(), clientsFile.c_str()) != 0) { printf("snapshot: cannot replace %s\n", clientsFile.c_str()); fflush(stdout); }
}
int main(int argc, char **argv)
{
	unsigned short port = argc > 1 ? (unsigned short)atoi(argv[1]) : 10000;
	clientsFile = argc > 2 ? argv[2] : getenv("NATPT_CLIENTS") ? getenv("NATPT_CLIENTS") : "/state/clients";
	RakPeerInterface *peer = RakPeerInterface::GetInstance();
	NatPunchthroughServer nps;
	NatPunchthroughServerDebugInterface_Printf dbg;
	nps.SetDebugInterface(&dbg);
	peer->AttachPlugin(&nps);
	SocketDescriptor sd(port, 0);
	StartupResult r = peer->Startup(1024, &sd, 1);
	if (r != RAKNET_STARTED) { printf("startup failed: %d\n", (int)r); return 1; }
	peer->SetMaximumIncomingConnections(1024);
	printf("NatPunchthroughServer on UDP %u, guid %s\n", port, peer->GetMyGUID().ToString());
	fflush(stdout);
	Snapshot();
	time_t written = time(NULL);
	for (;;)
	{
		bool changed = false;
		for (Packet *p = peer->Receive(); p; peer->DeallocatePacket(p), p = peer->Receive())
		{
			if (p->data[0] >= 134) continue;  // the game also sends its own message ids (134 and up) to every peer, this one included
			printf("id %u from %s guid %s\n", (unsigned)p->data[0], p->systemAddress.ToString(true), p->guid.ToString());
			fflush(stdout);
			if (p->data[0] == ID_NEW_INCOMING_CONNECTION)
			{
				std::string ip = p->systemAddress.ToString(false);
				if (ip.find(':') != std::string::npos) continue;  // IPv4 only: the file is for the server to learn an IPv4 address
				Client c = { ip, p->systemAddress.GetPort(), (long long)time(NULL) };
				clients[p->guid.ToString()] = c;
				changed = true;
			}
			else if (p->data[0] == ID_DISCONNECTION_NOTIFICATION || p->data[0] == ID_CONNECTION_LOST)
				changed |= clients.erase(p->guid.ToString()) > 0;
		}
		if (changed || time(NULL) - written >= 60) { Snapshot(); written = time(NULL); }
		RakSleep(30);
	}
}
