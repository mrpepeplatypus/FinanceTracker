using FinanceTracker.Localization;

namespace FinanceTracker.Services;

public sealed class SpendingCategoryCatalog : LocalizedCategorySuggestionCatalog, ISpendingCategoryCatalog
{
    private static readonly CategoryDefinition[] Definitions =
    {
        new(LocalizationKeys.SpendingCategoryGroceries, "shopping"),
        new(LocalizationKeys.SpendingCategoryRestaurant, "restaurant"),
        new(LocalizationKeys.SpendingCategoryCatering, "catering"),
        new(LocalizationKeys.SpendingCategoryCanteen, "canteen"),
        new(LocalizationKeys.SpendingCategoryFuel, "fuel"),
        new(LocalizationKeys.SpendingCategoryCarwash, "carwash"),
        new(LocalizationKeys.SpendingCategoryParking, "parking"),
        new(LocalizationKeys.SpendingCategoryTicket, "ticket"),
        new(LocalizationKeys.SpendingCategoryTrain, "train"),
        new(LocalizationKeys.SpendingCategoryUber, "uber"),
        new(LocalizationKeys.SpendingCategoryBolt, "bolt"),
        new(LocalizationKeys.SpendingCategoryInspection, "inspection"),
        new(LocalizationKeys.SpendingCategoryService, "service"),
        new(LocalizationKeys.SpendingCategoryRepair, "repair"),
        new(LocalizationKeys.SpendingCategoryTires, "tires"),
        new(LocalizationKeys.SpendingCategoryHighway, "highway"),
        new(LocalizationKeys.SpendingCategoryInsurance, "insurance"),
        new(LocalizationKeys.SpendingCategoryRent, "rent"),
        new(LocalizationKeys.SpendingCategoryElectricity, "electricity"),
        new(LocalizationKeys.SpendingCategoryGas, "gas"),
        new(LocalizationKeys.SpendingCategoryWater, "water"),
        new(LocalizationKeys.SpendingCategoryInternet, "internet"),
        new(LocalizationKeys.SpendingCategoryPhone, "phone"),
        new(LocalizationKeys.SpendingCategoryCleaning, "cleaning"),
        new(LocalizationKeys.SpendingCategoryFurniture, "furniture"),
        new(LocalizationKeys.SpendingCategoryRenovation, "renovation"),
        new(LocalizationKeys.SpendingCategoryGym, "gym"),
        new(LocalizationKeys.SpendingCategoryMembership, "membership"),
        new(LocalizationKeys.SpendingCategoryPool, "pool"),
        new(LocalizationKeys.SpendingCategorySupplements, "supplements"),
        new(LocalizationKeys.SpendingCategoryCreatine, "creatine"),
        new(LocalizationKeys.SpendingCategoryProtein, "protein"),
        new(LocalizationKeys.SpendingCategoryPharmacy, "pharmacy"),
        new(LocalizationKeys.SpendingCategoryMedicine, "medicine"),
        new(LocalizationKeys.SpendingCategoryDoctor, "doctor"),
        new(LocalizationKeys.SpendingCategoryDentist, "dentist"),
        new(LocalizationKeys.SpendingCategoryHairdresser, "hairdresser"),
        new(LocalizationKeys.SpendingCategoryBarber, "barber"),
        new(LocalizationKeys.SpendingCategoryCosmetics, "cosmetics"),
        new(LocalizationKeys.SpendingCategoryPerfume, "perfume"),
        new(LocalizationKeys.SpendingCategoryClothes, "clothes"),
        new(LocalizationKeys.SpendingCategoryShoes, "shoes"),
        new(LocalizationKeys.SpendingCategorySubscriptions, "subscriptions"),
        new(LocalizationKeys.SpendingCategorySpotify, "spotify"),
        new(LocalizationKeys.SpendingCategoryNetflix, "netflix"),
        new(LocalizationKeys.SpendingCategoryDisney, "disney"),
        new(LocalizationKeys.SpendingCategoryMax, "max"),
        new(LocalizationKeys.SpendingCategoryYouTube, "youtube"),
        new(LocalizationKeys.SpendingCategoryPlayStation, "playstation"),
        new(LocalizationKeys.SpendingCategoryXbox, "xbox"),
        new(LocalizationKeys.SpendingCategoryGames, "games"),
        new(LocalizationKeys.SpendingCategoryCinema, "cinema"),
        new(LocalizationKeys.SpendingCategoryConcert, "concert"),
        new(LocalizationKeys.SpendingCategoryBooks, "books"),
        new(LocalizationKeys.SpendingCategoryBar, "bar"),
        new(LocalizationKeys.SpendingCategoryGift, "gift"),
        new(LocalizationKeys.SpendingCategoryVacation, "vacation"),
        new(LocalizationKeys.SpendingCategoryFlights, "flights"),
        new(LocalizationKeys.SpendingCategoryAccommodation, "accommodation"),
        new(LocalizationKeys.SpendingCategoryHotel, "hotel"),
        new(LocalizationKeys.SpendingCategoryAirbnb, "airbnb"),
        new(LocalizationKeys.SpendingCategorySouvenirs, "souvenirs"),
        new(LocalizationKeys.SpendingCategoryStudies, "studies"),
        new(LocalizationKeys.SpendingCategoryCourse, "course"),
        new(LocalizationKeys.SpendingCategoryTraining, "training"),
        new(LocalizationKeys.SpendingCategoryPhotocopy, "photocopy"),
        new(LocalizationKeys.SpendingCategoryPrinting, "printing"),
        new(LocalizationKeys.SpendingCategoryElectronics, "electronics"),
        new(LocalizationKeys.SpendingCategoryAccessories, "accessories"),
        new(LocalizationKeys.SpendingCategoryFee, "fee"),
        new(LocalizationKeys.SpendingCategoryDonation, "donation"),
        new(LocalizationKeys.SpendingCategoryContribution, "contribution")
    };

    public static SpendingCategoryCatalog Default { get; } = new();

    public SpendingCategoryCatalog()
        : base(Definitions)
    {
    }
}
