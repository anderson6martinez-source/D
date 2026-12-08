using System;
using System.Collections.Generic;
using System.Linq;
using Engine;
using GameEntitySystem;

namespace Game
{
	// Traspaso de Gigante Pequeno: veneno de serpiente y animales que se defienden en manada
	public class FaunaSalvajesLoader : ModLoader
	{
		private class Mordida { public ComponentCreature Victima; public float VidaAntes; public double Revisar; }

		private Project proyecto;
		private double revision;
		private double proximaHuida, proximaComida;
		private readonly Dictionary<ComponentCreature, double> hambre = new Dictionary<ComponentCreature, double>();
		private readonly System.Random azar = new System.Random();
		private readonly HashSet<Entity> suscritos = new HashSet<Entity>();
		private readonly List<Mordida> mordidas = new List<Mordida>();

		// todos los animales que se defienden y su rencor: si los golpeas siguen peleando con quien los golpeo
		// (hasta que se aleje mas de 40 bloques, muera o pasen 2 minutos sin que los vuelva a golpear)
		public static readonly string[] Bisontes = { "BisonSchoetensacki", "BisonOccidentalis", "BisonPriscus", "BisonAntiquus", "BisonLatifrons" };
		public static bool EsBisonte(string n) { return Array.IndexOf(Bisontes, n) >= 0; }

		private static readonly string[] Defensores = { "BisonSchoetensacki", "BisonOccidentalis", "BisonPriscus", "BisonAntiquus", "BisonLatifrons", "TejonMiel", "DragonKomodo", "Capibara", "BueyAlmizclero", "Gloton", "Gorila", "Puercoespin", "SerpienteAliados", "JabaliAliados", "Zorro", "Buitre", "Suricata", "Perezoso", "DiabloEspinoso", "IguanaMarina", "TortugaMatamata", "Picozapato", "Binturong", "DemonioTasmania", "TapirCentroamericano" };
		private const double MemoriaRencor = 120.0;
		private class Rencor { public ComponentCreature Atacante; public double Hasta; }
		private readonly Dictionary<ComponentCreature, Rencor> rencores = new Dictionary<ComponentCreature, Rencor>();
		private double proximoRencor;
		private readonly Dictionary<ComponentCreature, (double Hasta, double Siguiente)> veneno = new Dictionary<ComponentCreature, (double, double)>();

		public override void __ModInitialize()
		{
			ModsManager.RegisterHook("OnMinerHit", this);
			ModsManager.RegisterHook("OnProjectLoaded", this);
			ModsManager.RegisterHook("OnProjectDisposed", this);
			ModsManager.RegisterHook("SubsystemUpdate", this);
			ModsManager.RegisterHook("ChaseBehaviorScoreTarget", this);
		}


		// buey y gorila son pacificos: nunca eligen objetivo solos; solo atacan al que los golpea (Attack() no usa este puntaje)
		public override void ChaseBehaviorScoreTarget(ComponentChaseBehavior persecucion, ComponentCreature objetivo, ref float puntaje)
		{
			if (persecucion == null) { return; }
			// si ya lo esta persiguiendo (porque lo golpeo) NO lo marques como invalido: el juego revisa este puntaje
			// mientras dura la pelea y, si es 0 por mas de 3 segundos, el animal abandona la persecucion y huye
			if (objetivo != null && persecucion.Target == objetivo) { return; }
			string n = persecucion.Entity.ValuesDictionary.DatabaseObject.Name;
			if (EsBisonte(n) || n == "BueyAlmizclero" || n == "Gorila" || n == "Capibara" || n == "SerpienteAliados" || n == "Zorro" || n == "Buitre" || n == "Suricata" || n == "DiabloEspinoso" || n == "IguanaMarina" || n == "TortugaMatamata" || n == "Picozapato" || n == "Binturong" || n == "TapirCentroamericano") { puntaje = 0f; }
		}

		public override void OnProjectLoaded(Project project) { Limpiar(); proyecto = project; }
		public override void OnProjectDisposed() { Limpiar(); proyecto = null; }
		private void Limpiar() { hambre.Clear(); revision = 0; suscritos.Clear(); mordidas.Clear(); veneno.Clear(); rencores.Clear(); }

		private static string Nombre(ComponentCreature c) => c.Entity.ValuesDictionary.DatabaseObject.Name;
		private static bool Viva(ComponentCreature c) => c != null && c.ComponentHealth != null && c.ComponentHealth.Health > 0f && c.ComponentBody != null;
		private static bool EsDefensor(ComponentCreature c) => Array.IndexOf(Defensores, Nombre(c)) >= 0;

		public override void OnMinerHit(ComponentMiner miner, ComponentBody componentBody, Vector3 hitPoint, Vector3 hitDirection, ref float attackPower, ref float playerProbability, ref float creatureProbability, out bool hitted)
		{
			hitted = false;
			if (proyecto == null || miner.Entity.ValuesDictionary.DatabaseObject.Name != "SerpienteAliados") { return; }
			var victima = componentBody.Entity.FindComponent<ComponentCreature>(false);
			var tiempo = proyecto.FindSubsystem<SubsystemTime>(false);
			if (tiempo == null || !Viva(victima)) { return; }
			mordidas.Add(new Mordida { Victima = victima, VidaAntes = victima.ComponentHealth.Health, Revisar = tiempo.GameTime + 0.15 });
		}

		public override void SubsystemUpdate(float dt)
		{
			if (proyecto == null) { return; }
			var tiempo = proyecto.FindSubsystem<SubsystemTime>(false);
			var spawn = proyecto.FindSubsystem<SubsystemCreatureSpawn>(false);
			if (tiempo == null || spawn == null) { return; }
			double ahora = tiempo.GameTime;
			HuidaSerpientes(ahora);
			ConfigurarDefensa(ahora);
			MantenerPelea(ahora);
			Carroneros(ahora);
			Comer(ahora);
			Cacerias(ahora);

			// solo envenena si la mordida de verdad quito vida
			foreach (Mordida m in mordidas.Where(m => ahora >= m.Revisar).ToList())
			{
				mordidas.Remove(m);
				if (!Viva(m.Victima) || m.Victima.ComponentHealth.Health >= m.VidaAntes) { continue; }
				double siguiente = veneno.TryGetValue(m.Victima, out var v) ? v.Siguiente : ahora + 1.0;
				if (!veneno.ContainsKey(m.Victima) && m.Victima is ComponentPlayer j && j.ComponentGui != null)
				{
					j.ComponentGui.DisplaySmallMessage("¡Te envenenó una serpiente!", new Color(120, 255, 120), false, false);
				}
				veneno[m.Victima] = (ahora + 6.0, siguiente);
			}

			foreach (ComponentCreature c in veneno.Keys.ToList())
			{
				var v = veneno[c];
				if (!Viva(c) || ahora >= v.Hasta + 0.01) { veneno.Remove(c); continue; }
				if (ahora < v.Siguiente) { continue; }
				veneno[c] = (v.Hasta, ahora + 1.0);
				c.ComponentHealth.Injure(0.05f, null, false, "Veneno de serpiente");
			}

			if (ahora < revision) { return; }
			revision = ahora + 0.5;
			foreach (ComponentCreature c in spawn.Creatures)
			{
				if (c.ComponentHealth == null || !EsAnimal(c) || !suscritos.Add(c.Entity)) { continue; }
				ComponentCreature animal = c;
				animal.ComponentHealth.Injured += herida => AlSerHerido(animal, herida?.Attacker);
			}
		}


		// el buey pasta (convierte ccesped en tierra) y el dragon se come la carne del suelo; ambos se curan un poco
		private static bool EsCarne(int valor)
		{
			int b = Terrain.ExtractContents(valor);
			string n = BlocksManager.Blocks[b].GetType().Name;
			return n == "RawMeatBlock" || n == "CookedMeatBlock" || n == "RottenMeatBlock" || n == "RawFishBlock" || n == "CookedFishBlock";
		}

		private void Comer(double ahora)
		{
			if (ahora < proximaComida) { return; }
			proximaComida = ahora + 1.0;
			var spawn = proyecto.FindSubsystem<SubsystemCreatureSpawn>(false);
			var terreno = proyecto.FindSubsystem<SubsystemTerrain>(false);
			var suelo = proyecto.FindSubsystem<SubsystemPickables>(false);
			if (spawn == null || terreno == null) { return; }
			int cesped = BlocksManager.FindBlockByTypeName("GrassBlock", false)?.BlockIndex ?? -1;
			int tierra = BlocksManager.FindBlockByTypeName("DirtBlock", false)?.BlockIndex ?? -1;
			foreach (ComponentCreature c in spawn.Creatures.ToList())
			{
				if (!Viva(c)) { continue; }
				string n = Nombre(c);
				bool buey = n == "BueyAlmizclero" || EsBisonte(n), dragon = n == "DragonKomodo" || n == "Zorro" || n == "Buitre";
				if (!buey && !dragon) { continue; }
				var caza = c.Entity.FindComponent<ComponentChaseBehavior>(false);
				var camino = c.Entity.FindComponent<ComponentPathfinding>(false);
				if (camino == null || (caza != null && caza.Target != null && Viva(caza.Target))) { continue; }
				if (!hambre.TryGetValue(c, out double listo)) { listo = ahora + 5.0 + azar.NextDouble() * 20.0; hambre[c] = listo; }
				if (ahora < listo) { continue; }
				Vector3 pos = c.ComponentBody.Position;
				if (buey && cesped >= 0 && tierra >= 0)
				{
					Point3? mejor = null; float md = 1e9f;
					int bx = (int)Math.Floor(pos.X), by = (int)Math.Floor(pos.Y), bz = (int)Math.Floor(pos.Z);
					for (int x = bx - 7; x <= bx + 7; x++)
					{
						for (int z = bz - 7; z <= bz + 7; z++)
						{
							for (int y = by - 2; y <= by; y++)
							{
								if (Terrain.ExtractContents(terreno.Terrain.GetCellValueFast(x, y, z)) != cesped) { continue; }
								float d = (x + 0.5f - pos.X) * (x + 0.5f - pos.X) + (z + 0.5f - pos.Z) * (z + 0.5f - pos.Z);
								if (d < md) { md = d; mejor = new Point3(x, y, z); }
							}
						}
					}
					if (mejor == null) { hambre[c] = ahora + 20.0; continue; }
					if (md < 2.25f)
					{
						terreno.ChangeCell(mejor.Value.X, mejor.Value.Y, mejor.Value.Z, Terrain.MakeBlockValue(tierra, 0, 0), true);
						c.ComponentHealth.Heal(0.1f);
						camino.Stop();
						hambre[c] = ahora + 40.0 + azar.NextDouble() * 40.0;
					}
					else { camino.SetDestination(new Vector3(mejor.Value.X + 0.5f, mejor.Value.Y + 1f, mejor.Value.Z + 0.5f), 0.6f, 1f, 200, useRandomMovements: false, ignoreHeightDifference: false, raycastDestination: false, null); }
				}
				else if (dragon && suelo != null)
				{
					Pickable mejorP = null; float md = 14f;
					foreach (Pickable p in suelo.Pickables)
					{
						if (p.ToRemove || p.Count <= 0 || !EsCarne(p.Value)) { continue; }
						float d = Vector3.Distance(p.Position, pos);
						if (d < md) { md = d; mejorP = p; }
					}
					if (mejorP == null) { hambre[c] = ahora + 5.0; continue; }
					if (md < 1.6f)
					{
						mejorP.Count--;
						if (mejorP.Count <= 0) { mejorP.ToRemove = true; }
						c.ComponentHealth.Heal(0.15f);
						camino.Stop();
						hambre[c] = ahora + 3.0;
					}
					else { camino.SetDestination(mejorP.Position, 0.8f, 1f, 200, useRandomMovements: false, ignoreHeightDifference: false, raycastDestination: false, null); }
				}
			}
			foreach (ComponentCreature k in hambre.Keys.ToList()) { if (!Viva(k)) { hambre.Remove(k); } }
		}

		// el tapir centroamericano solo es presa del jaguar y el puma
		private static bool CazaTapir(string n) { return n.StartsWith("Jaguar") || n.StartsWith("Puma"); }

		// los bisontes son presa: lobos, leones, tigres y demas carnivoros los cazan si estan a menos de 22 bloques
		private static readonly string[] Depredadores = { "Wolf", "Coyote", "Hyena", "Werewolf", "Jaguar", "Puma", "Leopard", "Lion", "Tiger", "Bear" };
		private static bool EsDepredador(string n) { foreach (string d in Depredadores) { if (n.StartsWith(d)) { return true; } } return false; }
		private double proximaCaceria;
		private void Cacerias(double ahora)
		{
			if (ahora < proximaCaceria) { return; }
			proximaCaceria = ahora + 3.0;
			var spawn = proyecto.FindSubsystem<SubsystemCreatureSpawn>(false);
			if (spawn == null) { return; }
			var todos = spawn.Creatures.ToList();
			var presas = todos.Where(c => Viva(c) && (EsBisonte(Nombre(c)) || Nombre(c) == "TapirCentroamericano")).ToList();
			if (presas.Count == 0) { return; }
			foreach (ComponentCreature d in todos)
			{
				if (!Viva(d) || !EsDepredador(Nombre(d))) { continue; }
				var caza = d.Entity.FindComponent<ComponentChaseBehavior>(false);
				if (caza == null || (caza.Target != null && Viva(caza.Target))) { continue; }
				if (d.ComponentHealth.Health < 0.4f || azar.NextDouble() > 0.4) { continue; }
				ComponentCreature mejor = null; float md = 22f;
				foreach (ComponentCreature presa in presas)
				{
					if (Nombre(presa) == "TapirCentroamericano" && !CazaTapir(Nombre(d))) { continue; }
					float dist = Vector3.Distance(d.ComponentBody.Position, presa.ComponentBody.Position);
					if (dist < md) { md = dist; mejor = presa; }
				}
				if (mejor != null) { caza.Attack(mejor, 30f, 25f, false); }
			}
		}

		// el buitre sigue y pica a quien anda muy herido; con salud normal no molesta
		private double proximoCarronero;
		private void Carroneros(double ahora)
		{
			if (ahora < proximoCarronero) { return; }
			proximoCarronero = ahora + 0.5;
			var spawn = proyecto.FindSubsystem<SubsystemCreatureSpawn>(false);
			var jugadores = proyecto.FindSubsystem<SubsystemPlayers>(false);
			if (spawn == null || jugadores == null) { return; }
			foreach (ComponentCreature b in spawn.Creatures.ToList())
			{
				if (!Viva(b) || Nombre(b) != "Buitre") { continue; }
				var caza = b.Entity.FindComponent<ComponentChaseBehavior>(false);
				if (caza == null || (caza.Target != null && Viva(caza.Target))) { continue; }
				if (b.ComponentHealth.Health < 0.3f) { continue; }
				foreach (ComponentPlayer j in jugadores.ComponentPlayers)
				{
					if (!Viva(j) || j.ComponentHealth.Health >= 0.4f) { continue; }
					if (Vector3.Distance(b.ComponentBody.Position, j.ComponentBody.Position) < 18f) { caza.Attack(j, 20f, 12f, true); break; }
				}
			}
		}

		// que se defiendan hasta el final: persecucion larga al ser golpeados y sin huir salvo casi muertos
		private double proximaConfig;
		private void ConfigurarDefensa(double ahora)
		{
			if (ahora < proximaConfig) { return; }
			proximaConfig = ahora + 2.0;
			var spawn = proyecto.FindSubsystem<SubsystemCreatureSpawn>(false);
			if (spawn == null) { return; }
			foreach (ComponentCreature c in spawn.Creatures.ToList())
			{
				string n = Nombre(c);
				float huir;
				bool pacifico = true; // los pacificos nunca atacan solos, asi que se les quita el minimo de vida para atacar
				if (EsBisonte(n) || n == "BueyAlmizclero" || n == "Gorila" || n == "Capibara") { huir = 0f; }
				else if (n == "SerpienteAliados" || n == "Zorro" || n == "Suricata" || n == "DiabloEspinoso" || n == "IguanaMarina" || n == "TortugaMatamata" || n == "Picozapato" || n == "Binturong" || n == "TapirCentroamericano") { huir = 0.1f; }
				else if (n == "Buitre") { huir = 0.3f; }
				else if (n == "TejonMiel" || n == "DragonKomodo" || n == "Gloton" || n == "Puercoespin" || n == "JabaliAliados" || n == "Perezoso" || n == "DemonioTasmania") { huir = 0.1f; pacifico = false; }
				else { continue; }
				var caza = c.Entity.FindComponent<ComponentChaseBehavior>(false);
				if (caza != null)
				{
					caza.ChaseRangeOnAttacked = 40f;
					caza.ChaseTimeOnAttacked = 40f;
					caza.ChasePersistentOnAttacked = true;
					if (pacifico) { caza.MinHealthToAttackActively = 0f; }
					// el juego hace huir (prioridad 100) a todo el que recibe un golpe, aunque tenga la vida completa; la huida real por poca vida (300) sigue ganando
					caza.ImportanceLevelPersistent = 250f;
					caza.ImportanceLevelNonPersistent = 250f;
				}
				var corre = c.Entity.FindComponent<ComponentRunAwayBehavior>(false);
				if (corre != null) { corre.LowHealthToEscape = huir; }
			}
		}

		// la serpiente huye del jugador y solo muerde si la acorralan (o si la golpean, eso lo maneja el ChaseBehavior)
		private void HuidaSerpientes(double ahora)
		{
			if (ahora < proximaHuida) { return; }
			proximaHuida = ahora + 0.25;
			var spawn = proyecto.FindSubsystem<SubsystemCreatureSpawn>(false);
			var jugadores = proyecto.FindSubsystem<SubsystemPlayers>(false);
			if (spawn == null || jugadores == null) { return; }
			foreach (ComponentCreature s in spawn.Creatures)
			{
				if (!Viva(s) || (Nombre(s) != "SerpienteAliados" && Nombre(s) != "Zorro" && Nombre(s) != "Suricata")) { continue; }
				var caza = s.Entity.FindComponent<ComponentChaseBehavior>(false);
				var camino = s.Entity.FindComponent<ComponentPathfinding>(false);
				if (camino == null || (caza != null && caza.Target != null && Viva(caza.Target))) { continue; }
				ComponentCreature cerca = null;
				float mejor = 9f;
				foreach (ComponentPlayer j in jugadores.ComponentPlayers)
				{
					if (!Viva(j)) { continue; }
					float d = Vector3.Distance(s.ComponentBody.Position, j.ComponentBody.Position);
					if (d < mejor) { mejor = d; cerca = j; }
				}
				if (Nombre(s) == "Suricata")
				{
					foreach (ComponentCreature b in spawn.Creatures)
					{
						if (!Viva(b) || Nombre(b) != "Buitre") { continue; }
						float d = Vector3.Distance(s.ComponentBody.Position, b.ComponentBody.Position);
						if (d < Math.Min(mejor, 13f)) { mejor = d; cerca = b; }
					}
				}
				if (cerca == null) { continue; }
				if (mejor < 2.2f && caza != null && cerca is ComponentPlayer) { caza.Attack(cerca, 14f, 10f, true); continue; }
				Vector3 lejos = s.ComponentBody.Position - cerca.ComponentBody.Position;
				lejos.Y = 0f;
				if (lejos.LengthSquared() < 0.01f) { lejos = new Vector3(1f, 0f, 0f); }
				lejos = Vector3.Normalize(lejos);
				camino.SetDestination(s.ComponentBody.Position + lejos * 10f, 1f, 1.5f, 200, useRandomMovements: false, ignoreHeightDifference: false, raycastDestination: false, null);
			}
		}

		// cada golpe que recibe renueva la persecucion: se defiende hasta que el agresor muera, se aleje o el animal quede casi muerto
		private void Reatacar(ComponentCreature victima, ComponentCreature atacante)
		{
			if (!Viva(victima) || !Viva(atacante) || atacante == victima) { return; }
			Recordar(victima, atacante);
			victima.Entity.FindComponent<ComponentChaseBehavior>(false)?.Attack(atacante, 40f, 30f, true);
		}

		private void Recordar(ComponentCreature victima, ComponentCreature atacante)
		{
			var tiempo = proyecto?.FindSubsystem<SubsystemTime>(false);
			if (tiempo == null) { return; }
			rencores[victima] = new Rencor { Atacante = atacante, Hasta = tiempo.GameTime + MemoriaRencor };
		}

		// si el animal esta sano y su agresor sigue cerca pero ya no lo persigue (el juego lo saco de la pelea),
		// vuelve a atacarlo; solo se rinde si le queda menos vida que su umbral de huida y vuelve cuando se cure
		private void MantenerPelea(double ahora)
		{
			if (ahora < proximoRencor) { return; }
			proximoRencor = ahora + 0.5;
			foreach (var par in rencores.ToList())
			{
				ComponentCreature c = par.Key;
				Rencor r = par.Value;
				if (!Viva(c) || !Viva(r.Atacante) || !c.Entity.IsAddedToProject || !r.Atacante.Entity.IsAddedToProject || ahora > r.Hasta) { rencores.Remove(c); continue; }
				var caza = c.Entity.FindComponent<ComponentChaseBehavior>(false);
				if (caza == null || (caza.IsActive && caza.Target == r.Atacante)) { continue; }
				var corre = c.Entity.FindComponent<ComponentRunAwayBehavior>(false);
				float huir = corre != null ? corre.LowHealthToEscape : (Nombre(c) == "Buitre" ? 0.3f : 0f); // el buitre huye volando (FlyAway), no con RunAway
				if (huir > 0f && c.ComponentHealth.Health < huir + 0.1f) { continue; }
				if (Vector3.Distance(c.ComponentBody.Position, r.Atacante.ComponentBody.Position) > 40f) { continue; }
				caza.Attack(r.Atacante, 40f, 30f, true);
			}
		}

		// todos los animales se defienden entre ellos: si hieren a uno, los de su misma especie (o familia)
		// que esten a menos de 22 bloques atacan al agresor; los de la mod ademas le guardan rencor
		private static readonly string[] NoAnimales = { "Aliado", "Aliado2", "Bandido", "BandidoFuerte", "Minotauro", "MinotauroTraidor", "Mercader", "Zombi" };
		private static bool EsAnimal(ComponentCreature c)
		{
			if (c is ComponentPlayer || c.Entity.FindComponent<ComponentPlayer>(false) != null) { return false; }
			string n = Nombre(c);
			if (Array.IndexOf(NoAnimales, n) >= 0 || n.Contains("Player")) { return false; }
			// humanos de otros mods: se descartan por su modelo humano (el gorila si cuenta como animal)
			if (n != "Gorila" && c.Entity.FindComponent<ComponentHumanModel>(false) != null) { return false; }
			return true;
		}

		// especie o familia: los bisontes juntos, jabalies juntos, vacas con toros, osos juntos; el coyote aparte de los lobos
		private static string Familia(string n)
		{
			if (string.IsNullOrEmpty(n)) { return null; }
			if (EsBisonte(n) || n == "Bison") { return "Bisonte"; }
			if (n == "JabaliAliados" || n == "Wildboar") { return "Jabali"; }
			if (n.StartsWith("Cow") || n.StartsWith("Bull")) { return "Vacuno"; }
			if (n == "Wolf_Coyote") { return "Coyote"; }
			int i = n.IndexOf('_');
			return i > 0 ? n.Substring(0, i) : n;
		}

		private void AlSerHerido(ComponentCreature victima, ComponentCreature atacante)
		{
			if (!Viva(victima) || !Viva(atacante) || atacante == victima) { return; }
			if (EsDefensor(victima)) { Reatacar(victima, atacante); }
			AyudarManada(victima, atacante);
		}

		private void AyudarManada(ComponentCreature victima, ComponentCreature atacante)
		{
			var spawn = proyecto?.FindSubsystem<SubsystemCreatureSpawn>(false);
			string familia = Familia(Nombre(victima));
			if (spawn == null || familia == null || Familia(Nombre(atacante)) == familia) { return; }
			foreach (ComponentCreature otro in spawn.Creatures.ToList())
			{
				if (otro == victima || otro == atacante || !Viva(otro) || Familia(Nombre(otro)) != familia || !EsAnimal(otro)) { continue; }
				if (Vector3.Distance(victima.ComponentBody.Position, otro.ComponentBody.Position) > 22f) { continue; }
				var caza = otro.Entity.FindComponent<ComponentChaseBehavior>(false);
				if (caza == null) { continue; } // los que no saben atacar (caballos, aves, peces pequenos...) no pueden ayudar
				var corre = otro.Entity.FindComponent<ComponentRunAwayBehavior>(false);
				if (corre != null && corre.LowHealthToEscape > 0f && otro.ComponentHealth.Health < corre.LowHealthToEscape + 0.1f) { continue; }
				Recordar(otro, atacante);
				if (caza.Target == null || !Viva(caza.Target)) { caza.Attack(atacante, 40f, 30f, true); }
			}
		}
	}
}
