using BodyBalanceSignage;
using BodyBalanceSignage.RhythmGame;
using UnityEngine;
using VContainer;
using VContainer.Unity;

public class GameLifetimeScope : LifetimeScope
{
    protected override void Configure(IContainerBuilder builder)
    {
        builder.RegisterComponentInHierarchy<GameView>().As<IGameView>();
        builder.RegisterComponentInHierarchy<NoteObjectSpawner>();
        builder.RegisterComponentInHierarchy<SoundManager>();
        builder.RegisterComponentInHierarchy<BodyBalanceManager>();
        builder.Register(_ => LoadSettings(), Lifetime.Singleton);
        builder.Register(container =>
        {
            var chartCsv = container.Resolve<RhythmGameSettings>().ChartCsv;
            if (chartCsv == null)
            {
                Debug.LogError("[RhythmGameSettings] Chart CSV is not assigned.");
                return new ChartData(120f, 4, 0f, System.Array.Empty<Note>());
            }
            return container.Resolve<ChartLoader>().Load(chartCsv);
        }, Lifetime.Singleton);
        builder.Register(container => container.Resolve<RhythmGameSettings>().LaneResolverSettings, Lifetime.Singleton);
        builder.Register(container => container.Resolve<RhythmGameSettings>().JudgementSettings, Lifetime.Singleton);
        builder.Register<GameModel>(Lifetime.Singleton);
        builder.Register<ChartLoader>(Lifetime.Singleton);
        builder.Register<LaneResolver>(Lifetime.Singleton);
        builder.Register<JudgementSystem>(Lifetime.Singleton);
        builder.RegisterEntryPoint<BalanceSource>().AsSelf();
        builder.RegisterEntryPoint<GamePresenter>();
    }

    static RhythmGameSettings LoadSettings()
    {
        var settings = Resources.Load<RhythmGameSettings>("RhythmGameSettings");
        if (settings == null)
            Debug.LogError("[GameLifetimeScope] Resources/RhythmGameSettings.asset is not found.");
        return settings;
    }
}
