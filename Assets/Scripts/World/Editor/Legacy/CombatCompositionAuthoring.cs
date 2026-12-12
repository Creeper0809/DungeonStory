using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Combat;
using DungeonStory.World.Content;
using DungeonStory.World.Spatial;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    // Explicit, one-time Demo content installation. Existing authored assets are
    // reused unchanged; shared Sandbox definitions are cloned before wiring.
    public static class CombatCompositionAuthoring
    {
        public const string Root="Assets/Settings/World/Demo/CombatComposition/";
        private const string Sandbox="Assets/Settings/World/SandboxContent/";
        private static readonly string[] Keys={"corrosion","bleeding","knockback","stun","freeze","flame","shock","darkness","fear","balance"};
        private static readonly string[] Labels={"부식","출혈","넉백","기절","빙결","화염","전격","암흑","공포","제어 저항"};

        [MenuItem("DungeonStory/Demo/Install Combat Composition")]
        public static void InstallDemo()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Finish Play, compilation and import before installing combat content.");
            var catalog=Require<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var equipmentTemplate=Require<EquipmentCatalogSO>(Sandbox+"Equipment/Equipment catalog.asset");
            var scenarioTemplate=Require<CampaignScenarioSO>("Assets/Settings/World/Demo/DemoCampaign.asset");
            var invaderTemplate=Require<InvaderBlueprintSO>(Sandbox+"Scout invader.asset");
            var trapTemplate=Require<FacilityBlueprintSO>(Sandbox+"Traps/Tunable stone trap.asset");
            var frameTemplate=Require<TrapFrameSO>(Sandbox+"Traps/Stone falling frame.asset");
            using(var edit=new SerializedObject(catalog))
            {
                RequireCompatible(edit,"combatReactions",null,Root+"Combat reactions.asset");
                RequireCompatible(edit,"forcedMotion",null,Root+"Forced motion.asset");
                RequireCompatible(edit,"equipment",equipmentTemplate,Root+"Equipment catalog.asset");
                RequireCompatible(edit,"campaignScenario",scenarioTemplate,Root+"Campaign.asset");
            }
            // Only actual channels already registered by this Demo may be used.
            var channels=References<EnvironmentChannelSO>(catalog,"channels");
            var light=channels.SingleOrDefault(value=>value.Id=="light")??throw new InvalidOperationException("Demo must register its actual light channel.");
            var steam=channels.SingleOrDefault(value=>value.Id=="gas.steam");
            var tags=new WorldTagSO[Keys.Length];var states=new CombatStatusSO[Keys.Length];
            for(int i=0;i<Keys.Length;i++)
            {
                int index=i;
                tags[i]=Asset<WorldTagSO>("Tags/"+Keys[i]+".asset",data=>Text(data,"id","#combat-"+Keys[index]));
                states[i]=Asset<CombatStatusSO>("States/"+Keys[i]+".asset",data=>
                {
                    Ref(data,"tag",tags[index]);Text(data,"displayName",Labels[index]);Number(data,"maximum",10);Number(data,"seconds",index==3?2:8);
                    Number(data,"decayPerSecond",index==8?.2:index==9?.5:0);Number(data,"interval",0);Integer(data,"stacking",(int)StatusStacking.Add);Integer(data,"duration",(int)StatusDuration.Refresh);
                    Flag(data,"blocksActions",index==3);var mods=Property(data,"modifiers");mods.arraySize=0;
                    if(index==0)Modifier(mods,CombatFactor.Armor,-.08,.2,1);
                    if(index==4){Modifier(mods,CombatFactor.Movement,-.08,.2,1);Modifier(mods,CombatFactor.AttackSpeed,-.06,.3,1);}
                    if(index==7)Modifier(mods,CombatFactor.Accuracy,-.08,.25,1);
                    if(index==9)Modifier(mods,CombatFactor.KnockbackResistance,.8,1,9);
                });
            }
            var reactions=new List<CombatReactionSO>();
            var dark=Asset<CombatEnvironmentConditionSO>("Conditions/Actual darkness.asset",data=>{Ref(data,"channel",light);Number(data,"minimum",0);Number(data,"maximum",.25);});
            for(int i=0;i<9;i++)
            {
                // Instant displacement and discharge do not leave a timed body ailment.
                if(i==2||i==6)continue;
                int index=i;
                var add=StatusEffect(Keys[i]+" on impact",states[i],1);
                reactions.Add(Reaction(Keys[i]+" impact",CombatEventKind.Impact,tags[i],0,new CombatEffectSO[]{add},i==7?new CombatConditionSO[]{dark}:null));
            }
            var bleedCondition=StatusCondition("Bleeding present",states[1],.1,10);
            var armorCorrosion=Asset<CombatArmorCorrosionEffectSO>("Effects/Armor corrosion.asset",data=>
            {
                var value=Property(data,"fraction");value.FindPropertyRelative("constant").doubleValue=.02;
                value.FindPropertyRelative("eventScale").doubleValue=0;value.FindPropertyRelative("consumedScale").doubleValue=0;
            });
            reactions.Add(Reaction("Armor corrosion",CombatEventKind.Impact,tags[0],10,new CombatEffectSO[]{armorCorrosion}));
            var vapor=Asset<EnvironmentChannelSO>("Environment/Fuel vapor.asset",data=>
            {Text(data,"id","gas.fuel-vapor");Text(data,"displayName","가연성 증기");Flag(data,"registerGas",true);Number(data,"diffusion",.25);Number(data,"airQualityPenalty",.5);Number(data,"halfLifeSeconds",12);});
            using(var edit=new SerializedObject(catalog)){AddReferences(edit,"channels",new[]{vapor});Save(edit);}
            var vaporPresent=Asset<CombatEnvironmentConditionSO>("Conditions/Fuel vapor present.asset",data=>
            {Ref(data,"channel",vapor);Number(data,"minimum",10);Number(data,"maximum",100);});
            var explosion=Reaction("Fuel vapor ignition",CombatEventKind.Impact,tags[5],110,
                new CombatEffectSO[]{Damage("Fuel vapor pressure",1,0,.3,WeaponDamageKind.Blunt)},
                new CombatConditionSO[]{vaporPresent},radius:2,maximumTargets:8);
            using(var edit=new SerializedObject(explosion))
            {
                var costs=Property(edit,"environmentCosts");costs.arraySize=1;
                costs.GetArrayElementAtIndex(0).FindPropertyRelative("channel").objectReferenceValue=vapor;
                costs.GetArrayElementAtIndex(0).FindPropertyRelative("amount").floatValue=10;
                Flag(edit,"hostileOnly",false);Save(edit);
            }
            reactions.Add(explosion);
            var bleed=Asset<CombatBloodLossEffectSO>("Effects/Movement blood loss.asset",data=>{Number(data,"constant",0);Number(data,"perEvent",.001);Number(data,"perConsumed",0);});
            reactions.Add(Reaction("Bleeding movement",CombatEventKind.Moved,null,0,new CombatEffectSO[]{bleed},new CombatConditionSO[]{bleedCondition}));
            var burn=Asset<CombatBurnEffectSO>("Effects/Actual burn.asset",data=>{Number(data,"constant",.25);Number(data,"perEvent",.25);Number(data,"perConsumed",0);Number(data,"seconds",4);});
            reactions.Add(Reaction("Flame burn",CombatEventKind.Impact,tags[5],10,new CombatEffectSO[]{burn}));
            var shock=Damage("Shock impact",2,0,1,WeaponDamageKind.Blunt);
            reactions.Add(Reaction("Electrical discharge",CombatEventKind.Impact,tags[6],10,new CombatEffectSO[]{shock}));
            var freezePresent=StatusCondition("Freeze present",states[4],1,10);
            var frozenTag=Asset<WorldTagSO>("Tags/frozen.asset",data=>Text(data,"id","#combat-frozen"));
            var frozen=Asset<CombatStatusSO>("States/frozen.asset",data=>
            {
                Ref(data,"tag",frozenTag);Text(data,"displayName","동결");Number(data,"maximum",1);Number(data,"seconds",3);
                Number(data,"decayPerSecond",0);Number(data,"interval",0);Integer(data,"stacking",(int)StatusStacking.Add);
                Integer(data,"duration",(int)StatusDuration.Refresh);Flag(data,"blocksActions",true);Property(data,"modifiers").arraySize=0;
            });
            reactions.Add(Reaction("Freeze threshold",CombatEventKind.StatusApplied,tags[4],40,
                new CombatEffectSO[]{StatusEffect("Freeze lock",frozen,1)},new CombatConditionSO[]{StatusCondition("Freeze threshold",states[4],5,10)}));
            using(var edit=new SerializedObject(catalog)){AddReferences(edit,"tags",new[]{frozenTag});Save(edit);}
            var stun=StatusEffect("Conducted stun",states[3],1);
            reactions.Add(Reaction("Frozen conductor",CombatEventKind.Impact,tags[6],100,new CombatEffectSO[]{stun,Damage("Conducted damage",2,0,2.5,WeaponDamageKind.Blunt)},new CombatConditionSO[]{freezePresent},states[4],1,3,3));
            var thermalEffects=new List<CombatEffectSO>{Damage("Thermal fracture",1,0,4,WeaponDamageKind.Blunt)};
            if(steam)
                thermalEffects.Add(Asset<CombatEmissionEffectSO>("Effects/Actual steam.asset",data=>{Ref(data,"channel",steam);Amount(data,0,0,.15);}));
            reactions.Add(Reaction("Thermal fracture",CombatEventKind.Impact,tags[5],100,thermalEffects.ToArray(),new CombatConditionSO[]{freezePresent},states[4],1));
            var corroded=StatusCondition("Corrosion present",states[0],1,10);
            reactions.Add(Reaction("Corroded fracture",CombatEventKind.Impact,tags[4],90,new CombatEffectSO[]{Damage("Corroded fracture",2,0,3.5,WeaponDamageKind.Pierce)},new CombatConditionSO[]{corroded},states[0],1));
            // Resistance accumulates across accepted hits; the short protection window
            // has its own status so the first hit cannot suppress the entire curve.
            using(var edit=new SerializedObject(states[9]))
            {
                if(Property(edit,"displayName").stringValue=="균형 유지" && Property(edit,"decayPerSecond").doubleValue==0)
                {Text(edit,"displayName","제어 저항");Number(edit,"decayPerSecond",.5);Save(edit);}
            }
            var steadyTag=Asset<WorldTagSO>("Tags/steady.asset",data=>Text(data,"id","#combat-steady"));
            var steady=Asset<CombatStatusSO>("States/steady.asset",data=>
            {
                Ref(data,"tag",steadyTag);Text(data,"displayName","균형 유지");Number(data,"maximum",1);Number(data,"seconds",.75);
                Number(data,"decayPerSecond",0);Number(data,"interval",0);Integer(data,"stacking",(int)StatusStacking.Add);
                Integer(data,"duration",(int)StatusDuration.Refresh);Flag(data,"blocksActions",false);Property(data,"modifiers").arraySize=0;
            });
            using(var edit=new SerializedObject(catalog)){AddReferences(edit,"tags",new[]{steadyTag});Save(edit);}
            var balanced=StatusCondition("Balance ready",steady,0,.5);
            using(var edit=new SerializedObject(balanced))
            {
                if(Property(edit,"status").objectReferenceValue==states[9] && Property(edit,"minimum").doubleValue==0 && Property(edit,"maximum").doubleValue==.5)
                {Ref(edit,"status",steady);Save(edit);}
            }
            var push=Asset<CombatDisplacementEffectSO>("Effects/Directional impulse.asset",data=>{Amount(data,180,60,0);Flag(data,"eventDirection",true);Number(data,"x",1);Number(data,"y",0);});
            reactions.Add(Reaction("Directional knockback",CombatEventKind.Impact,tags[2],100,new CombatEffectSO[]{push,StatusEffect("Control resistance",states[9],1)},new CombatConditionSO[]{balanced}));
            reactions.Add(Reaction("Regain balance",CombatEventKind.StatusApplied,tags[9],100,
                new CombatEffectSO[]{StatusEffect("Brief balance",steady,1)},
                new CombatConditionSO[]{StatusCondition("Repeated control threshold",states[9],3,10)}));
            var fearReady=StatusCondition("Fear threshold",states[8],2,10);
            var flee=Asset<CombatControlEffectSO>("Effects/Flee.asset",data=>{Integer(data,"control",(int)CombatControl.Flee);Amount(data,3,0,0);});
            reactions.Add(Reaction("Fear threshold",CombatEventKind.StatusApplied,tags[8],10,new CombatEffectSO[]{flee},new CombatConditionSO[]{fearReady},states[8],2));
            var authoredStates=states.Concat(new[]{frozen,steady}).ToArray();
            var reactionCatalog=Asset<CombatReactionCatalogSO>("Combat reactions.asset",data=>{Refs(data,"statuses",authoredStates);Refs(data,"reactions",reactions);});
            using(var edit=new SerializedObject(reactionCatalog)){AddReferences(edit,"statuses",authoredStates);AddReferences(edit,"reactions",reactions);Save(edit);}
            var motion=Asset<ForcedMotionProfileSO>("Forced motion.asset",data=>{Number(data,"gravity",24);Number(data,"terminalSpeed",20);Number(data,"friction",8);Number(data,"safeFallHeight",2);Number(data,"injuryPerCell",.06);Number(data,"maximumInjury",.6);});
            var equipment=Clone(equipmentTemplate,"Equipment catalog.asset",null);
            InstallWeapons(catalog,equipment,equipmentTemplate,tags);
            InstallTraps(catalog,trapTemplate,frameTemplate,tags);
            CombatTrapArtAuthoring.Install();
            CombatTrapdoorAuthoring.InstallDemoRearm();
            InstallRaids(catalog,scenarioTemplate,invaderTemplate);
            CombatSiegeAuthoring.InstallDemoSiege(catalog);
            CombatSiegeRecoveryAuthoring.InstallDemoRecovery();
            CombatRaidSupplyAuthoring.InstallDemoSupplies();
            InstallPurification(catalog,equipment,equipmentTemplate,invaderTemplate,reactionCatalog,states,tags,light);
            CombatHostileCaptureAuthoring.InstallDemo();
            CombatShieldAuthoring.InstallDemoShields();
            CombatTroopClothingAuthoring.InstallDemoClothing();
            CombatRiskAuthoring.InstallDemo();
            using(var edit=new SerializedObject(catalog))
            { AddReferences(edit,"tags",tags);Ref(edit,"combatReactions",reactionCatalog);Ref(edit,"forcedMotion",motion);Ref(edit,"equipment",equipment);Save(edit); }
            CombatRaidAmmunitionAuthoring.InstallDemo();
            CombatSurfaceIceAuthoring.InstallDemo();
            Debug.Log("CombatCompositionAuthoring installed Demo SO composition at "+Root+". Steam output "+(steam?"uses the existing registered channel.":"was omitted: no registered steam channel exists."));
        }

        private static void InstallWeapons(WorldContentCatalogSO catalog,EquipmentCatalogSO equipment,EquipmentCatalogSO template,WorldTagSO[] tags)
        {
            var definitions=References<EquipmentDefinitionSO>(template,"definitions");
            var basicItem=Require<WorldItemSO>(Sandbox+"Longsword.asset");
            var eliteItem=Require<WorldItemSO>(Sandbox+"Equipment/Weapons/Item weapon_heavy-matchlock.asset");
            var siegeItem=Require<WorldItemSO>(Sandbox+"Equipment/Weapons/Item weapon_siege-arbalest.asset");
            EquipmentDefinitionSO Definition(WorldItemSO item)=>definitions.SingleOrDefault(value=>value.Item==item)??throw new InvalidOperationException("Missing actual Demo equipment for "+item.name);
            // Demo-owned definitions retain the actual item identity and all mounts,
            // appearance and material features. Sandbox combat behavior stays intact.
            var replacements=new Dictionary<EquipmentDefinitionSO,EquipmentDefinitionSO>();
            replacements.Add(Definition(basicItem),ReplaceWeaponDefinition(equipment,Definition(basicItem),tags[1],"Regular blade"));
            replacements.Add(Definition(eliteItem),ReplaceWeaponDefinition(equipment,Definition(eliteItem),tags[2],"Mechanized matchlock"));
            replacements.Add(Definition(siegeItem),ReplaceWeaponDefinition(equipment,Definition(siegeItem),tags[3],"Siege arbalest"));
            // Policies refer to definition SOs, not item IDs. Clone those relationships
            // alongside the replaced definitions so real auto-equipping remains valid.
            var policies=References<EquipmentPolicySO>(template,"policies");
            for(int i=0;i<policies.Length;i++)
            {
                var original=policies[i];int policyIndex=i;
                var policy=Clone(original,"Weapons/Policy "+i+".asset",data=>
                {Text(data,"id","combat-policy:"+policyIndex);var rules=Property(data,"rules");for(int r=0;r<rules.arraySize;r++){var choices=rules.GetArrayElementAtIndex(r).FindPropertyRelative("choices");for(int c=0;c<choices.arraySize;c++){var choice=choices.GetArrayElementAtIndex(c);if(choice.objectReferenceValue is EquipmentDefinitionSO selected && replacements.TryGetValue(selected,out var replacement))choice.objectReferenceValue=replacement;}}});
                using var edit=new SerializedObject(equipment);var list=Property(edit,"policies");for(int j=0;j<list.arraySize;j++)if(list.GetArrayElementAtIndex(j).objectReferenceValue==original)list.GetArrayElementAtIndex(j).objectReferenceValue=policy;Save(edit);
            }
            var source=Definition(basicItem);
            var forgeRecipe=Require<FacilityRecipeSO>(Sandbox+"Outfitting/Forge longsword.asset");
            var recipes=new List<FacilityRecipeSO>();
            var products=new List<WorldItemSO>();
            for(int i=0;i<9;i++)
            {
                int index=i;string key="composed-"+Keys[i];
                var item=Clone(basicItem,"Weapons/"+key+" item.asset",data=>{Text(data,"id","weapon:"+key);Text(data,"displayName",Labels[index]+" 검");});
                products.Add(item);
                var definition=CloneWeaponDefinition(source,item,tags[i],"Variant "+Keys[i]);
                using(var edit=new SerializedObject(equipment)){AddReferences(edit,"definitions",new[]{definition});Save(edit);}
                using(var edit=new SerializedObject(catalog)){AddReferences(edit,"items",new[]{item});Save(edit);}
                recipes.Add(Clone(forgeRecipe,"Weapons/Forge "+key+".asset",data=>
                {
                    Text(data,"recipeKey","combat-forge:"+key);
                    var outputs=Property(data,"outputs");outputs.arraySize=1;
                    outputs.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue=item;
                    outputs.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue=1;
                }));
            }
            InstallWeaponRecipes(catalog,forgeRecipe,recipes,products);
        }

        private static void InstallWeaponRecipes(WorldContentCatalogSO catalog,FacilityRecipeSO baseRecipe,List<FacilityRecipeSO> recipes,List<WorldItemSO> products)
        {
            var original=Require<FacilityBlueprintSO>(Sandbox+"Outfitting/Blacksmith workbench.asset");
            var forge=Clone(original,"Weapons/Blacksmith workbench.asset",null);
            var originalInventory=References<FacilityFeatureSO>(original,"features").OfType<FacilityInventorySO>().Single();
            var inventory=Clone(originalInventory,"Weapons/Blacksmith inventory.asset",null);
            using(var edit=new SerializedObject(inventory))
            {
                if(Property(edit,"allowedItems").arraySize>0)AddReferences(edit,"allowedItems",products);
                Save(edit);
            }
            using(var edit=new SerializedObject(forge))
            {
                var features=Property(edit,"features");
                for(int i=0;i<features.arraySize;i++)if(features.GetArrayElementAtIndex(i).objectReferenceValue==originalInventory)features.GetArrayElementAtIndex(i).objectReferenceValue=inventory;
                AddReferences(edit,"features",recipes);Save(edit);
            }
            using(var edit=new SerializedObject(catalog))
            {
                var facilities=Property(edit,"facilities");
                for(int i=0;i<facilities.arraySize;i++)
                    if(facilities.GetArrayElementAtIndex(i).objectReferenceValue==original)facilities.GetArrayElementAtIndex(i).objectReferenceValue=forge;
                Save(edit);
            }
            ResearchCatalogSO research;
            using(var edit=new SerializedObject(catalog))research=Property(edit,"research").objectReferenceValue as ResearchCatalogSO;
            if(!research)throw new InvalidOperationException("Combat crafting requires the Demo research catalog.");
            foreach(var project in References<ResearchProjectSO>(research,"projects"))
            {
                using var edit=new SerializedObject(project);
                var facilities=Property(edit,"unlockedFacilities");
                for(int i=0;i<facilities.arraySize;i++)if(facilities.GetArrayElementAtIndex(i).objectReferenceValue==original)facilities.GetArrayElementAtIndex(i).objectReferenceValue=forge;
                var unlocks=Property(edit,"unlockedRecipes");bool unlocksBase=false;
                for(int i=0;i<unlocks.arraySize;i++)
                {
                    var row=unlocks.GetArrayElementAtIndex(i);var facility=row.FindPropertyRelative("facility");
                    if(facility.objectReferenceValue==original)facility.objectReferenceValue=forge;
                    if(facility.objectReferenceValue==forge && row.FindPropertyRelative("recipe").objectReferenceValue==baseRecipe)unlocksBase=true;
                }
                if(unlocksBase)foreach(var recipe in recipes)
                {
                    bool present=false;
                    for(int i=0;i<unlocks.arraySize;i++)if(unlocks.GetArrayElementAtIndex(i).FindPropertyRelative("recipe").objectReferenceValue==recipe){present=true;break;}
                    if(present)continue;
                    var row=unlocks.GetArrayElementAtIndex(unlocks.arraySize++);
                    row.FindPropertyRelative("facility").objectReferenceValue=forge;row.FindPropertyRelative("recipe").objectReferenceValue=recipe;
                }
                Save(edit);
            }
        }
        private static EquipmentDefinitionSO ReplaceWeaponDefinition(EquipmentCatalogSO equipment,EquipmentDefinitionSO source,WorldTagSO tag,string key)
        {
            var definition=CloneWeaponDefinition(source,source.Item,tag,key);
            using var edit=new SerializedObject(equipment);var values=Property(edit,"definitions");
            for(int i=0;i<values.arraySize;i++)if(values.GetArrayElementAtIndex(i).objectReferenceValue==source)values.GetArrayElementAtIndex(i).objectReferenceValue=definition;
            Save(edit);return definition;
        }
        private static EquipmentDefinitionSO CloneWeaponDefinition(EquipmentDefinitionSO source,WorldItemSO item,WorldTagSO tag,string key)
        {
            var features=References<EquipmentFeatureSO>(source,"features");var weapon=features.OfType<WeaponSpecSO>().SingleOrDefault()??throw new InvalidOperationException("Expected one combat weapon on "+source.name);
            var spec=Clone(weapon,"Weapons/"+key+" spec.asset",data=>{Text(data,"id","combat-weapon:"+key.Replace(' ','-').ToLowerInvariant());Ref(data,"impactTag",tag);});
            var replaced=features.Select(value=>value==weapon?(EquipmentFeatureSO)spec:value).ToArray();
            var definition=Clone(source,"Weapons/"+key+" equipment.asset",data=>{Text(data,"id","combat-gear:"+key.Replace(' ','-').ToLowerInvariant());Text(data,"label",item.DisplayName);Ref(data,"item",item);Refs(data,"features",replaced);});
            CombatEquipmentArtAuthoring.RegisterDerivedGear(source,definition);
            return definition;
        }
        private static void InstallTraps(WorldContentCatalogSO catalog,FacilityBlueprintSO facilityTemplate,TrapFrameSO frameTemplate,WorldTagSO[] tags)
        {
            var hostile=Asset<DefenseEligibilitySO>("Traps/Hostile activation.asset",data=>Integer(data,"policy",0));
            var inheritedEligibility=Require<DefenseEligibilitySO>(Sandbox+"Traps/Explicit any person eligibility.asset");
            // These are real buildable blueprints using existing supply/art/materials.
            // A boundary actuator still requires a real matching constructed boundary.
            var payloads=new[]{"Spikes","Knockback","Stun","Trapdoor"};
            for(int i=0;i<payloads.Length;i++)
            {
                int index=i;TrapEffectSO effect;
                if(i==3)effect=Asset<TrapBoundaryEffectSO>("Traps/Trapdoor actuator.asset",data=>{Integer(data,"axis",(int)BoundaryAxis.Horizontal);Integer(data,"offsetX",-1);Integer(data,"offsetY",0);Flag(data,"open",true);Number(data,"outputCost",1);});
                else effect=Asset<TrapCombatEventEffectSO>("Traps/"+payloads[i]+" impact.asset",data=>{Ref(data,"eventTag",tags[index==0?1:index==1?2:3]);Number(data,"amount",1);Number(data,"outputCost",1);});
                var fixedEffects=new List<TrapEffectSO>{effect};
                if(i==0)fixedEffects.Add(Asset<TrapImpactEffectSO>("Traps/Spike puncture.asset",data=>{Integer(data,"damageKind",(int)WeaponDamageKind.Pierce);Number(data,"damage",2);Number(data,"penetration",1);Number(data,"outputCostPerUnit",1);}));
                var frame=Clone(frameTemplate,"Traps/"+payloads[i]+" frame.asset",data=>{Text(data,"id","combat-trap:"+payloads[index].ToLowerInvariant());Refs(data,"slots",Array.Empty<Object>());Refs(data,"allowedPayloads",Array.Empty<Object>());Refs(data,"fixedEffects",fixedEffects);});
                using(var frameEdit=new SerializedObject(frame))
                {
                    if(Property(frameEdit,"eligibility").objectReferenceValue==inheritedEligibility)
                    {Ref(frameEdit,"eligibility",hostile);Save(frameEdit);}
                }
                var features=References<ScriptableObject>(facilityTemplate,"features");
                var trapFeature=features.SingleOrDefault(value=>HasProperty(value,"frame"))??throw new InvalidOperationException("Missing frame feature on trap blueprint.");
                var feature=Clone(trapFeature,"Traps/"+payloads[i]+" feature.asset",data=>Ref(data,"frame",frame));
                var clonedFeatures=features.Select(value=>value==trapFeature?feature:value).ToArray();
                var blueprint=Clone(facilityTemplate,"Traps/"+payloads[i]+" blueprint.asset",data=>{Text(data,"id","combat-facility:"+payloads[index].ToLowerInvariant());Text(data,"displayName",payloads[index]=="Spikes"?"가시 함정":payloads[index]=="Knockback"?"밀치기 함정":payloads[index]=="Stun"?"기절 함정":"활판문 작동기");Refs(data,"features",clonedFeatures);});
                using(var authored=new SerializedObject(blueprint))
                {
                    var cells=Property(authored,"cells");bool inherited=cells.arraySize==9;
                    for(int c=0;c<cells.arraySize&&inherited;c++)
                    {
                        var cell=cells.GetArrayElementAtIndex(c);
                        inherited=cell.FindPropertyRelative("x").intValue==c%3&&cell.FindPropertyRelative("y").intValue==c/3;
                    }
                    // These low floor mechanisms occupy one cell; keep custom layouts intact.
                    if(inherited){cells.arraySize=1;cells.GetArrayElementAtIndex(0).FindPropertyRelative("x").intValue=0;cells.GetArrayElementAtIndex(0).FindPropertyRelative("y").intValue=0;Save(authored);}
                }
                using var edit=new SerializedObject(catalog);AddReferences(edit,"facilities",new[]{blueprint});Save(edit);
            }
        }
        private static void InstallRaids(WorldContentCatalogSO catalog,CampaignScenarioSO scenarioTemplate,InvaderBlueprintSO invaderTemplate)
        {
            var programs=new[]{Require<FortRecruitmentProfileSO>(Sandbox+"Campaign/Capital basic recruitment.asset"),Require<FortRecruitmentProfileSO>(Sandbox+"Campaign/Capital elite recruitment.asset"),Require<FortRecruitmentProfileSO>(Sandbox+"Campaign/Capital siege recruitment.asset")};
            var troops=new InvaderBlueprintSO[3];
            for(int i=0;i<troops.Length;i++)
            {
                int index=i;using var program=new SerializedObject(programs[i]);var weapon=Property(program,"weapon").objectReferenceValue;var species=Property(program,"species").objectReferenceValue;
                troops[i]=Clone(invaderTemplate,"Raids/Troop "+i+".asset",data=>{Text(data,"id","combat-invader:formation-"+index);Ref(data,"humanTraining",null);Ref(data,"species",species);Refs(data,"equipment",new[]{weapon});});
            }
            var sources=References<RaidSourceSO>(scenarioTemplate,"sources");
            var source=Require<RaidSourceSO>(Sandbox+"Campaign/Capital source.asset");
            if(!sources.Contains(source))throw new InvalidOperationException("Expected actual Capital source in Demo campaign.");
            var awareness=Asset<CampaignAwarenessSO>("Raids/Awareness.asset",data=>{Number(data,"maximum",100);Number(data,"returnReportGain",5);Number(data,"decayPerSecond",0);});
            var rosters=new RaidRosterSO[3];var stages=new RaidStageSO[3];
            for(int stage=0;stage<3;stage++)
            {
                int index=stage;
                rosters[stage]=Asset<RaidRosterSO>("Raids/Roster "+stage+".asset",data=>
                {var entries=Property(data,"entries");entries.arraySize=index+1;for(int j=0;j<=index;j++){var row=entries.GetArrayElementAtIndex(j);row.FindPropertyRelative("invader").objectReferenceValue=troops[j];row.FindPropertyRelative("count").intValue=j==0?2:1;row.FindPropertyRelative("recruitment").objectReferenceValue=programs[j];}});
                stages[stage]=Asset<RaidStageSO>("Raids/Stage "+stage+".asset",null);
                using var stageEdit=new SerializedObject(stages[stage]);Ref(stageEdit,"roster",rosters[index]);Refs(stageEdit,"requiredCapturedSites",Array.Empty<Object>());
                Flag(stageEdit,"requiresFirstRaidCompletion",index>0);Number(stageEdit,"minimumAwareness",index*10);Save(stageEdit);
            }
            var composedSource=Clone(source,"Raids/Capital source.asset",data=>{Text(data,"id","combat-raid-source:capital");Ref(data,"recruitment",null);Ref(data,"roster",rosters[0]);Refs(data,"stages",stages);});
            var effects=References<CampaignSiteEffectSO>(scenarioTemplate,"effects");
            var remappedEffects=new CampaignSiteEffectSO[effects.Length];
            for(int i=0;i<effects.Length;i++)
            {
                var effect=effects[i];
                if(!HasProperty(effect,"targets"))throw new InvalidOperationException("Unsupported campaign support relation on "+effect.name);
                remappedEffects[i]=Clone(effect,"Raids/Support "+i+".asset",data=>
                {var targets=Property(data,"targets");for(int j=0;j<targets.arraySize;j++)if(targets.GetArrayElementAtIndex(j).objectReferenceValue==source)targets.GetArrayElementAtIndex(j).objectReferenceValue=composedSource;});
            }
            var campaign=Clone(scenarioTemplate,"Campaign.asset",data=>{Refs(data,"sources",sources.Select(value=>value==source?composedSource:value).ToArray());Refs(data,"effects",remappedEffects);});
            using(var campaignEdit=new SerializedObject(campaign)){Ref(campaignEdit,"awareness",awareness);Save(campaignEdit);}
            using var edit=new SerializedObject(catalog);AddReferences(edit,"invaders",troops);Ref(edit,"campaignScenario",campaign);Save(edit);
        }

        private static void InstallPurification(WorldContentCatalogSO catalog,EquipmentCatalogSO demoEquipment,EquipmentCatalogSO sharedEquipment,
            InvaderBlueprintSO invaderTemplate,CombatReactionCatalogSO reactionCatalog,CombatStatusSO[] states,WorldTagSO[] tags,EnvironmentChannelSO light)
        {
            var sandboxCatalog=Require<WorldContentCatalogSO>(Sandbox+"WorldCatalog.asset");
            var fort=Require<FortressSiteSO>(Sandbox+"WorldMap/Human capital.asset");
            var garrison=Require<GarrisonProfileSO>(Sandbox+"Campaign/Capital garrison.asset");
            var basic=Require<FortRecruitmentProfileSO>(Sandbox+"Campaign/Capital basic recruitment.asset");
            var blade=References<EquipmentDefinitionSO>(sharedEquipment,"definitions").Single(value=>value.Item==Require<WorldItemSO>(Sandbox+"Longsword.asset"));
            var manaTag=Asset<WorldTagSO>("Tags/mana-interference.asset",data=>Text(data,"id","#combat-mana-interference"));
            var captureTag=Asset<WorldTagSO>("Tags/capture-pressure.asset",data=>Text(data,"id","#combat-capture-pressure"));
            var ignition=Asset<CombatIgnitionEffectSO>("Effects/Purification ignition.asset",data=>Amount(data,2,0,0));
            var block=Asset<CombatManaBlockEffectSO>("Effects/Mana interruption.asset",data=>Amount(data,5,0,0));
            var captureHit=Asset<CombatDamageEffectSO>("Effects/Capture nonlethal impact.asset",data=>{Amount(data,20,0,0);Number(data,"penetration",0);Integer(data,"kind",(int)WeaponDamageKind.Blunt);Flag(data,"nonlethal",true);});
            var arson=Reaction("Arson ignition",CombatEventKind.Impact,tags[5],20,new CombatEffectSO[]{ignition});
            var blocked=Reaction("Mana interruption",CombatEventKind.Impact,manaTag,20,new CombatEffectSO[]{block});
            var capture=Reaction("Capture incapacitation",CombatEventKind.Impact,captureTag,20,new CombatEffectSO[]{captureHit,StatusEffect("Capture stun",states[3],1)});
            using(var edit=new SerializedObject(reactionCatalog)){AddReferences(edit,"reactions",new[]{arson,blocked,capture});Save(edit);}
            var roles=new[]{"arson","radiance","interference","capture"};
            var names=new[]{"방화검","성광봉","차단검","포획봉"};
            var items=new WorldItemSO[4];var definitions=new EquipmentDefinitionSO[4];var programs=new FortRecruitmentProfileSO[4];var troops=new InvaderBlueprintSO[4];
            using var basicData=new SerializedObject(basic);var species=Property(basicData,"species").objectReferenceValue;
            var post=Property(basicData,"postEntryId").stringValue;
            for(int i=0;i<roles.Length;i++)
            {
                int index=i;
                items[i]=Clone(blade.Item,"Purification/"+roles[i]+" item.asset",data=>{Text(data,"id","weapon:purification-"+roles[index]);Text(data,"displayName",names[index]);});
                var tag=i==0?tags[5]:i==2?manaTag:i==3?captureTag:null;
                definitions[i]=CloneWeaponDefinition(blade,items[i],tag,"Purification "+roles[i]);
                if(i==3)
                {
                    // The physical hit publishes its event with zero damage. All
                    // injury then uses the authored nonlethal reaction, not a sword.
                    using var gear=new SerializedObject(definitions[i]);var features=Property(gear,"features");
                    var weapon=References<EquipmentFeatureSO>(definitions[i],"features").OfType<WeaponSpecSO>().Single();
                    var attacks=References<WeaponAttackSO>(weapon,"attacks");var safeAttacks=new WeaponAttackSO[attacks.Length];
                    for(int a=0;a<attacks.Length;a++)safeAttacks[a]=Clone(attacks[a],"Purification/Capture attack "+a+".asset",data=>{Number(data,"damage",0);Number(data,"penetration",0);Integer(data,"damageKind",(int)WeaponDamageKind.Blunt);});
                    using(var edit=new SerializedObject(weapon)){Refs(edit,"attacks",safeAttacks);Save(edit);}
                    // Legacy personal-melee features must not retain a lethal route.
                    var safeFeatures=References<EquipmentFeatureSO>(definitions[i],"features").Where(value=>value is not EquipmentPersonalWeaponFeatureSO).ToArray();
                    Refs(gear,"features",safeFeatures);Save(gear);
                }
                programs[i]=Clone(basic,"Purification/"+roles[i]+" recruitment.asset",data=>
                {Text(data,"id","combat-recruitment:"+roles[index]);Ref(data,"weapon",items[index]);Integer(data,"initialWeapons",2);Integer(data,"manpower",2);Integer(data,"targetGarrison",2);Number(data,"trainingSeconds",1200);});
                InvaderEnvironmentSourceSO source=null;
                if(i==1)source=Asset<InvaderEnvironmentSourceSO>("Purification/Carried radiance.asset",data=>{Ref(data,"channel",light);Ref(data,"requiredEquipment",items[index]);Number(data,"value",80);Integer(data,"radius",4);});
                var carriedSource=source;
                troops[i]=Clone(invaderTemplate,"Purification/"+roles[i]+" troop.asset",data=>
                {Text(data,"id","combat-invader:purification-"+roles[index]);Ref(data,"humanTraining",null);Ref(data,"species",species);Refs(data,"equipment",new[]{items[index]});Refs(data,"environmentSources",carriedSource?new[]{carriedSource}:Array.Empty<InvaderEnvironmentSourceSO>());});
            }
            // These finite origin definitions extend the shared Capital for new
            // games. Existing guards, inventory and saved worlds are not rewritten.
            using(var edit=new SerializedObject(fort)){if(Property(edit,"garrisonProfile").objectReferenceValue!=garrison)throw new InvalidOperationException("Capital has a custom garrison profile; preserve it before installing purification.");AddReferences(edit,"recruitmentProfiles",programs);Save(edit);}
            using(var edit=new SerializedObject(garrison))
            {
                var units=Property(edit,"units");
                for(int i=0;i<roles.Length;i++)
                {
                    string id="combat-unit:purification-"+roles[i];bool found=false;
                    for(int j=0;j<units.arraySize;j++)if(units.GetArrayElementAtIndex(j).FindPropertyRelative("id").stringValue==id){found=true;break;}
                    if(found)continue;
                    int next=units.arraySize++;var unit=units.GetArrayElementAtIndex(next);
                    unit.FindPropertyRelative("id").stringValue=id;unit.FindPropertyRelative("postEntryId").stringValue=post;unit.FindPropertyRelative("count").intValue=2;
                    unit.FindPropertyRelative("equipmentCapacity").intValue=25;unit.FindPropertyRelative("recruitment").objectReferenceValue=programs[i];unit.FindPropertyRelative("species").objectReferenceValue=species;
                    var equipment=unit.FindPropertyRelative("equipment");equipment.arraySize=1;equipment.GetArrayElementAtIndex(0).objectReferenceValue=items[i];
                }
                Save(edit);
            }
            var roster=Asset<RaidRosterSO>("Purification/Roster.asset",data=>
            {var entries=Property(data,"entries");entries.arraySize=roles.Length;for(int i=0;i<roles.Length;i++){var row=entries.GetArrayElementAtIndex(i);row.FindPropertyRelative("invader").objectReferenceValue=troops[i];row.FindPropertyRelative("count").intValue=1;row.FindPropertyRelative("recruitment").objectReferenceValue=programs[i];}});
            var previous=Require<RaidStageSO>(Root+"Raids/Stage 2.asset");
            var required=References<WorldSiteSO>(previous,"requiredCapturedSites");
            var stage=Asset<RaidStageSO>("Purification/Stage.asset",data=>{Ref(data,"roster",roster);Refs(data,"requiredCapturedSites",required);Flag(data,"requiresFirstRaidCompletion",true);});
            using(var stageEdit=new SerializedObject(stage)){Refs(stageEdit,"requiredCapturedSites",Array.Empty<Object>());Number(stageEdit,"minimumAwareness",40);Save(stageEdit);}
            var sourceAsset=Require<RaidSourceSO>(Root+"Raids/Capital source.asset");
            using(var edit=new SerializedObject(sourceAsset)){AddReferences(edit,"stages",new[]{stage});Save(edit);}
            foreach(var target in new[]{catalog,sandboxCatalog})using(var edit=new SerializedObject(target))
            {AddReferences(edit,"tags",tags.Concat(new[]{manaTag,captureTag}));AddReferences(edit,"items",items);if(target==catalog)AddReferences(edit,"invaders",troops);Save(edit);}
            foreach(var target in new[]{demoEquipment,sharedEquipment})using(var edit=new SerializedObject(target)){AddReferences(edit,"definitions",definitions);Save(edit);}
        }

        private static CombatStatusEffectSO StatusEffect(string key,CombatStatusSO state,double value)=>Asset<CombatStatusEffectSO>("Effects/"+key+".asset",data=>{Ref(data,"status",state);Amount(data,value,0,0);});
        private static CombatStatusConditionSO StatusCondition(string key,CombatStatusSO state,double minimum,double maximum)=>Asset<CombatStatusConditionSO>("Conditions/"+key+".asset",data=>{Ref(data,"status",state);Number(data,"minimum",minimum);Number(data,"maximum",maximum);});
        private static CombatDamageEffectSO Damage(string key,double constant,double eventScale,double consumedScale,WeaponDamageKind kind)
        {
            var effect=Asset<CombatDamageEffectSO>("Effects/"+key+".asset",data=>{Amount(data,constant,eventScale,consumedScale);Number(data,"penetration",.1);Integer(data,"kind",(int)kind);Flag(data,"nonlethal",false);});
            // Correct only the original unpublished fractional authoring values to the existing raw-HP contract.
            using var edit=new SerializedObject(effect);var amount=Property(edit,"amount");
            if(Math.Abs(amount.FindPropertyRelative("constant").doubleValue-constant/100)<1e-8 &&
               Math.Abs(amount.FindPropertyRelative("eventScale").doubleValue-eventScale/100)<1e-8 &&
               Math.Abs(amount.FindPropertyRelative("consumedScale").doubleValue-consumedScale/100)<1e-8)
            {Amount(edit,constant,eventScale,consumedScale);Save(edit);}
            return effect;
        }
        private static CombatReactionSO Reaction(string key,CombatEventKind kind,WorldTagSO tag,int priority,CombatEffectSO[] effects,CombatConditionSO[] conditions=null,CombatStatusSO cost=null,double amount=0,double radius=0,int maximumTargets=1)
            =>Asset<CombatReactionSO>("Reactions/"+key+".asset",data=>
            {Text(data,"id","combat-reaction:"+key.Replace(' ','-').ToLowerInvariant());Integer(data,"eventKind",(int)kind);Ref(data,"eventTag",tag);Integer(data,"priority",priority);Refs(data,"effects",effects);Refs(data,"conditions",conditions??Array.Empty<CombatConditionSO>());Number(data,"radius",radius);Integer(data,"maximumTargets",maximumTargets);Flag(data,"hostileOnly",true);var costs=Property(data,"costs");costs.arraySize=cost?1:0;if(cost){var row=costs.GetArrayElementAtIndex(0);row.FindPropertyRelative("status").objectReferenceValue=cost;row.FindPropertyRelative("amount").doubleValue=amount;}});
        private static void Modifier(SerializedProperty modifiers,CombatFactor factor,double perUnit,double minimum,double maximum)
        {int i=modifiers.arraySize;modifiers.arraySize++;var row=modifiers.GetArrayElementAtIndex(i);row.FindPropertyRelative("factor").intValue=(int)factor;row.FindPropertyRelative("perUnit").doubleValue=perUnit;row.FindPropertyRelative("minimum").doubleValue=minimum;row.FindPropertyRelative("maximum").doubleValue=maximum;}
        private static void Amount(SerializedObject data,double constant,double eventScale,double consumedScale)
        {var amount=Property(data,"amount");amount.FindPropertyRelative("constant").doubleValue=constant;amount.FindPropertyRelative("eventScale").doubleValue=eventScale;amount.FindPropertyRelative("consumedScale").doubleValue=consumedScale;}
        private static T Require<T>(string path) where T:Object
        {var value=AssetDatabase.LoadAssetAtPath<T>(path)??throw new InvalidOperationException("Missing authoring input "+path);Clean(value);return value;}
        private static void Clean(Object value){if(EditorUtility.IsDirty(value))throw new InvalidOperationException("Preserving unsaved author changes on "+AssetDatabase.GetAssetPath(value));}
        private static T Asset<T>(string relative,Action<SerializedObject> initialize) where T:ScriptableObject
        {string path=Root+relative;var existing=AssetDatabase.LoadAssetAtPath<T>(path);if(existing){Clean(existing);return existing;}if(AssetDatabase.LoadMainAssetAtPath(path))throw new InvalidOperationException("Conflicting asset type at "+path);var value=ScriptableObject.CreateInstance<T>();Create(value,path,initialize);return value;}
        private static T Clone<T>(T template,string relative,Action<SerializedObject> initialize) where T:ScriptableObject
        {string path=Root+relative;var existing=AssetDatabase.LoadAssetAtPath<T>(path);if(existing){Clean(existing);return existing;}if(AssetDatabase.LoadMainAssetAtPath(path))throw new InvalidOperationException("Conflicting asset type at "+path);Clean(template);var value=Object.Instantiate(template);Create(value,path,initialize);return value;}
        private static void Create(ScriptableObject value,string path,Action<SerializedObject> initialize)
        {Folder(path.Substring(0,path.LastIndexOf('/')));using(var data=new SerializedObject(value)){initialize?.Invoke(data);data.ApplyModifiedPropertiesWithoutUndo();}AssetDatabase.CreateAsset(value,path);}
        private static void Folder(string path)
        {if(AssetDatabase.IsValidFolder(path))return;int split=path.LastIndexOf('/');Folder(path.Substring(0,split));AssetDatabase.CreateFolder(path.Substring(0,split),path.Substring(split+1));}
        private static SerializedProperty Property(SerializedObject data,string field)=>data.FindProperty(field)??throw new InvalidOperationException("Missing serialized field "+data.targetObject.GetType().Name+"."+field);
        private static bool HasProperty(Object value,string field){using var data=new SerializedObject(value);return data.FindProperty(field)!=null;}
        private static T[] References<T>(Object value,string field) where T:Object
        {Clean(value);using var data=new SerializedObject(value);var values=Property(data,field);var result=new T[values.arraySize];for(int i=0;i<result.Length;i++)result[i]=values.GetArrayElementAtIndex(i).objectReferenceValue as T??throw new InvalidOperationException("Missing reference "+field+"["+i+"] on "+value.name);return result;}
        private static void Refs<T>(SerializedObject data,string field,IEnumerable<T> values) where T:Object
        {var array=values.ToArray();var property=Property(data,field);property.arraySize=array.Length;for(int i=0;i<array.Length;i++)property.GetArrayElementAtIndex(i).objectReferenceValue=array[i];}
        private static void AddReferences<T>(SerializedObject data,string field,IEnumerable<T> values) where T:Object
        {var property=Property(data,field);foreach(var value in values){bool found=false;for(int i=0;i<property.arraySize;i++)if(property.GetArrayElementAtIndex(i).objectReferenceValue==value){found=true;break;}if(found)continue;int next=property.arraySize++;property.GetArrayElementAtIndex(next).objectReferenceValue=value;}}
        private static void RequireCompatible(SerializedObject data,string field,Object original,string ownedPath)
        {var current=Property(data,field).objectReferenceValue;if(current && current!=original && AssetDatabase.GetAssetPath(current)!=ownedPath)throw new InvalidOperationException("Preserving custom "+field+" on "+data.targetObject.name+"; installation cannot replace it.");}
        private static void Ref(SerializedObject data,string field,Object value)=>Property(data,field).objectReferenceValue=value;
        private static void Text(SerializedObject data,string field,string value)=>Property(data,field).stringValue=value;
        private static void Number(SerializedObject data,string field,double value){var property=Property(data,field);if(property.type=="float")property.floatValue=(float)value;else property.doubleValue=value;}
        private static void Integer(SerializedObject data,string field,int value)=>Property(data,field).intValue=value;
        private static void Flag(SerializedObject data,string field,bool value)=>Property(data,field).boolValue=value;
        private static void Save(SerializedObject data){if(!data.ApplyModifiedPropertiesWithoutUndo())return;EditorUtility.SetDirty(data.targetObject);AssetDatabase.SaveAssetIfDirty(data.targetObject);}
    }
}
